using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Execution;

public static class ReportSmsTemplate
{
    public const string Id="811872";
    public const string PublicOrigin="https://mahcsr.ir";
    public const int MaxParameterLength=40;
    public static bool IsApprovedOrigin(string? origin)=>string.Equals(origin,PublicOrigin,StringComparison.Ordinal)
        ||string.Equals(origin,PublicOrigin+"/",StringComparison.Ordinal);

    public static IReadOnlyDictionary<string,string>? Tokens(string? origin,string? title,ReportSmsObligation obligation)
    {
        if(!IsApprovedOrigin(origin)||string.IsNullOrWhiteSpace(title)||!ApprovedReportingBoundary.ValidIdentity(obligation.Identity)
            ||obligation.ReportId==Guid.Empty||obligation.PublicationAuditId==Guid.Empty)return null;
        var label=string.Join(" ",title.Split((char[]?)null,StringSplitOptions.RemoveEmptyEntries));
        if(label.Length>MaxParameterLength)
        {
            // Keep whole Unicode text elements, with room for an ellipsis.
            var e=System.Globalization.StringInfo.GetTextElementEnumerator(label);
            var shortLabel=new System.Text.StringBuilder();
            while(e.MoveNext())
            {
                var part=e.GetTextElement();
                if(shortLabel.Length+part.Length>MaxParameterLength-1)break;
                shortLabel.Append(part);
            }
            if(shortLabel.Length==0)return null;
            label=shortLabel.ToString().TrimEnd()+"…";
        }
        return new Dictionary<string,string>
        {
            ["PROJECT"]=label,
            ["LINK"]="r/"+obligation.PublicationAuditId.ToString("N")
        };
    }
}

// No local SMS dashboard or delivery reporting. Outbox only prevents automatic
// duplicate calls; accepted means provider acceptance, never handset delivery.
public sealed class ReportSmsDispatcher(IServiceScopeFactory scopes,IConfiguration configuration,
    ILogger<ReportSmsDispatcher> logger):BackgroundService
{
    private readonly string workerId="report-sms:"+Guid.NewGuid().ToString("N");
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try { if(!await DispatchOneAsync(stoppingToken))await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception){logger.LogError("Report SMS dispatch failed.");await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);}
        }
    }

    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        if(!configuration.GetValue<bool>("ExternalServices:Sms:ReportNotificationsEnabled")
            ||!string.Equals(configuration["ExternalServices:Sms:Provider"],"SmsIr",StringComparison.OrdinalIgnoreCase)
            ||string.IsNullOrWhiteSpace(configuration["ExternalServices:Sms:ApiKey"])
            ||configuration["ExternalServices:Sms:ReportNotificationTemplateId"]!=ReportSmsTemplate.Id
            ||!ReportSmsTemplate.IsApprovedOrigin(configuration["ExternalServices:Sms:ReportPublicOrigin"]))return false;
        await using var scope=scopes.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
        var now=DateTimeOffset.UtcNow;
        var pending=await db.OutboxMessages.AsNoTracking().Where(x=>x.EventType==ReportNotificationNotice.EventType
            &&x.PublishedAtUtc==null&&x.DeadLetteredAtUtc==null&&x.NextAttemptAtUtc<=now
            &&(x.LockedUntilUtc==null||x.LockedUntilUtc<=now)).OrderBy(x=>x.OccurredAtUtc).ThenBy(x=>x.Id).FirstOrDefaultAsync(ct);
        if(pending is null)return false;
        ReportSmsObligation? obligation;
        try{obligation=JsonSerializer.Deserialize<ReportSmsObligation>(pending.PayloadJson);}
        catch(JsonException){obligation=null;}
        // Revalidate complete source history before making any external call.
        var prepared=obligation is null?null:await scope.ServiceProvider.GetRequiredService<ReportNotificationPreparation>()
            .PrepareAsync(obligation.PublicationAuditId,ct);
        db.ChangeTracker.Clear();
        string? mobile=null;
        IReadOnlyDictionary<string,string>? tokens=null;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(obligation is not null)
                await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={obligation.Identity.ProjectId} FOR UPDATE",ct);
            var rows=await db.OutboxMessages.FromSqlInterpolated($"""
                SELECT * FROM moon.outbox_messages WHERE "Id"={pending.Id} FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct);
            var message=rows.SingleOrDefault();
            if(message is null||message.PublishedAtUtc!=null||message.DeadLetteredAtUtc!=null
                ||message.LockedUntilUtc>now||message.NextAttemptAtUtc>now)return true;
            if(message.PublishAttempts>0)
            {
                Stop(message,"sms_delivery_unknown");
            }
            else if(obligation is null||prepared?.Code!="already_prepared"
                ||message.PayloadJson!=pending.PayloadJson||message.CorrelationId!=obligation.PublicationAuditId.ToString("D"))
            {
                Defer(message,"sms_source_unavailable");
            }
            else
            {
                var expected=ReportNotificationNotice.Create(obligation,message.OccurredAtUtc);
                var published=await scope.ServiceProvider.GetRequiredService<ApprovedReportPublication>()
                    .VerifyPublishedAsync(obligation.PublicationAuditId,obligation.Identity,ct);
                var closure=await DirectFundingClosure.ReadCurrentAsync(db,obligation.Identity.ProjectId,ct);
                if(message.DeduplicationKey==expected.DeduplicationKey&&message.AggregateType==expected.AggregateType
                    &&message.AggregateId==expected.AggregateId&&published?.ReportId==obligation.ReportId
                    &&published.PublicDigest==obligation.PublicDigest&&closure.Code=="already_closed"
                    &&closure.AuditId==obligation.FundingClosureAuditId
                    &&await db.DirectFundingReceipts.AsNoTracking().AnyAsync(r=>r.ProjectId==obligation.Identity.ProjectId
                        &&r.ContributorRef==obligation.ContributorRef&&r.ContributorKind==obligation.ContributorKind,ct))
                {
                    var title=await db.ProjectVersions.AsNoTracking().Where(v=>v.ProjectId==obligation.Identity.ProjectId
                        &&v.Id==obligation.Identity.ApprovedVersionId).Select(v=>v.Title).SingleOrDefaultAsync(ct);
                    tokens=ReportSmsTemplate.Tokens(configuration["ExternalServices:Sms:ReportPublicOrigin"],title,obligation);
                    mobile=await ResolveMobileAsync(db,scope.ServiceProvider.GetRequiredService<KeycloakAccountClient>(),obligation,ct);
                }
                if(mobile is null||tokens is null)Defer(message,"sms_source_unavailable");
                else
                {
                    message.PublishAttempts=1;message.LockedBy=workerId;message.LockedUntilUtc=now.AddMinutes(2);
                }
            }
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        if(mobile is null||tokens is null)return true;
        SmsSendResult result;
        try{result=await scope.ServiceProvider.GetRequiredService<ISmsProvider>().SendOtpAsync(mobile,ReportSmsTemplate.Id,tokens,ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){result=new(false,"sms.ir",null,"sms_delivery_unknown");}
        db.ChangeTracker.Clear();
        await using var finish=await db.Database.BeginTransactionAsync(ct);
        var current=(await db.OutboxMessages.FromSqlInterpolated($"""
            SELECT * FROM moon.outbox_messages WHERE "Id"={pending.Id} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();
        if(current is null||current.LockedBy!=workerId||current.PublishedAtUtc!=null||current.DeadLetteredAtUtc!=null)return true;
        if(result.Accepted)
        {
            current.PublishedAtUtc=DateTimeOffset.UtcNow;current.LastError=null;current.LockedBy=null;current.LockedUntilUtc=null;
        }
        else if(result.ErrorCode=="sms_not_configured")
        {
            current.PublishAttempts=0;Defer(current,"sms_not_configured");
        }
        else Stop(current,"sms_delivery_unknown");
        await db.SaveChangesAsync(ct);await finish.CommitAsync(ct);return true;
    }

    private static async Task<string?> ResolveMobileAsync(MoonDbContext db,KeycloakAccountClient accounts,ReportSmsObligation value,CancellationToken ct)
    {
        // A guest has no account: read only the number recorded with actual reconciled receipts.
        if(value.ContributorKind=="INDIVIDUAL")
            return await IndividualReceiptContact.ResolveAsync(db,value.Identity.ProjectId,value.ContributorRef,ct);
        if(value.ContributorKind!="COMPANY")return null;
        var company=value.ContributorRef;
        var members=await (from m in db.Memberships.AsNoTracking()
            join u in db.Users.AsNoTracking() on m.UserId equals u.Id
            join o in db.Organizations.AsNoTracking() on m.OrganizationId equals o.Id
            where o.Id==company&&o.Type=="company"&&o.Status=="active"&&m.RoleId==SystemRoles.CompanyId&&m.IsActive&&u.IsActive
            select u.ExternalSubject).Distinct().Take(2).ToListAsync(ct);
        if(members.Count!=1)return null;
        var subject=members[0];
        var applications=await db.CompanyApplications.AsNoTracking().Where(a=>a.ActivatedOrganizationId==company
            &&a.Status=="approved"&&a.ActivationSubject==subject).Select(a=>a.Mobile).Take(2).ToListAsync(ct);
        if(applications.Count!=1)return null;
        var registered=await accounts.ReadCompanyNotificationMobileAsync(subject,ct);
        return registered is not null&&registered==KeycloakAccountClient.NormalizeMobile(applications[0])?registered:null;
    }

    private static void Defer(OutboxMessage message,string reason)
    {
        message.NextAttemptAtUtc=DateTimeOffset.UtcNow.AddMinutes(1);message.LastError=reason;
        message.LockedBy=null;message.LockedUntilUtc=null;
    }
    private static void Stop(OutboxMessage message,string reason)
    {
        message.DeadLetteredAtUtc=DateTimeOffset.UtcNow;message.LastError=reason;message.LockedBy=null;message.LockedUntilUtc=null;
    }
}
