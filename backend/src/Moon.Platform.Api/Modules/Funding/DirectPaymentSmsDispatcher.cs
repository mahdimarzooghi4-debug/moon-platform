using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

// Dedicated private delivery lane. The old funding_payment obligations are intentionally not consumed here.
public sealed class DirectPaymentSmsDispatcher(IServiceScopeFactory scopes,IConfiguration configuration,
    ILogger<DirectPaymentSmsDispatcher> logger):BackgroundService
{
    private readonly string workerId="direct-payment-sms:"+Guid.NewGuid().ToString("N");
    private sealed class DeliveryEvidence
    {
        public string Mobile {get;set;}="";
        public string BankReference {get;set;}="";
    }
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                if(!await DispatchOneAsync(stoppingToken))await Task.Delay(TimeSpan.FromSeconds(2),stoppingToken);
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception)
            {
                logger.LogError("Direct payment SMS dispatcher internal failure.");
                await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);
            }
        }
    }
    public async Task<bool> DispatchOneAsync(CancellationToken ct)
    {
        if(!configuration.GetValue<bool>("ExternalServices:Sms:PaymentConfirmationEnabled")
            ||!string.Equals(configuration["ExternalServices:Sms:Provider"],"SmsIr",StringComparison.OrdinalIgnoreCase)
            ||string.IsNullOrWhiteSpace(configuration["ExternalServices:Sms:ApiKey"])
            ||configuration[PaymentConfirmationSmsNotice.TemplateConfigurationKey]!="341233")return false;
        await using var scope=scopes.CreateAsyncScope();
        var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
        var provider=scope.ServiceProvider.GetRequiredService<ISmsProvider>();
        var now=DateTimeOffset.UtcNow;
        OutboxMessage? message;
        string mobile;
        Dictionary<string,string> tokens;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            message=(await db.OutboxMessages.FromSqlInterpolated($"""
                SELECT * FROM moon.outbox_messages
                WHERE "EventType"={PaymentConfirmationSmsNotice.EventType}
                  AND "AggregateType"={DirectPaymentSmsNotice.AggregateType}
                  AND "PublishedAtUtc" IS NULL AND "DeadLetteredAtUtc" IS NULL AND "NextAttemptAtUtc"<={now}
                  AND ("LockedUntilUtc" IS NULL OR "LockedUntilUtc"<={now})
                ORDER BY "OccurredAtUtc","Id" LIMIT 1 FOR UPDATE SKIP LOCKED
                """).ToListAsync(ct)).SingleOrDefault();
            if(message is null)return false;
            if(message.PublishAttempts>0)
            {
                Terminal(message,"sms_delivery_unknown");
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
            }
            DirectFundingReceipt? receipt=null;
            DeliveryEvidence? evidence=null;
            string? title=null;
            if(Guid.TryParse(message.AggregateId,out var id)&&message.DeduplicationKey==DirectPaymentSmsNotice.DeduplicationKey(id)
                &&message.PayloadJson=="{}")
            {
                receipt=await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==id,ct);
                if(receipt is not null&&receipt.AmountRial>0&&receipt.CommandId.ToString("D")==message.CorrelationId
                    &&receipt.ReceivedAtUtc==message.OccurredAtUtc)
                {
                    var subject=receipt.Id.ToString("D");
                    var reconciled=await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="direct_receipt"
                        &&x.SubjectId==subject&&x.Action=="funding.direct_receipt.reconciled"
                        &&x.ProjectId==receipt.ProjectId.ToString("D")&&x.OrganizationId==receipt.OrganizationId.ToString("D")
                        &&x.CorrelationId==receipt.CommandId.ToString("D"),ct);
                    var corrected=await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType=="direct_financial_correction"
                        &&x.SubjectId==DirectFinancialCorrection.Receipt+":"+subject
                        &&(x.Action==DirectFinancialCorrection.RequestAction||x.Action==DirectFinancialCorrection.ApprovalAction),ct);
                    if(reconciled&&!corrected)
                    {
                        evidence=await db.Database.SqlQuery<DeliveryEvidence>($"""
                            SELECT "Mobile","BankReference" FROM moon.direct_payment_sms_evidence WHERE "ReceiptId"={id}
                            """).SingleOrDefaultAsync(ct);
                        title=await db.ProjectVersions.AsNoTracking().Where(x=>x.Id==receipt.ProjectVersionId
                            &&x.ProjectId==receipt.ProjectId&&x.IsLocked).Select(x=>x.Title).SingleOrDefaultAsync(ct);
                    }
                }
            }
            if(receipt is null||evidence is null||string.IsNullOrWhiteSpace(title)
                ||KeycloakAccountClient.NormalizeMobile(evidence.Mobile)!=evidence.Mobile
                ||!PaymentConfirmationEvidence.ValidReference(evidence.BankReference)
                ||evidence.BankReference==receipt.TransactionFingerprint||evidence.BankReference==receipt.EvidenceRef
                ||evidence.BankReference==receipt.ReconciliationEvidenceRef)
            {
                Terminal(message,"sms_source_unverified");
                await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);return true;
            }
            mobile=evidence.Mobile;
            tokens=new() {["Project"]=title,["Amount"]=(receipt.AmountRial/10m).ToString("0.#",CultureInfo.InvariantCulture),
                ["Reference"]=evidence.BankReference};
            message.PublishAttempts=1;message.LockedBy=workerId;message.LockedUntilUtc=now.AddMinutes(2);
            await db.SaveChangesAsync(ct);await tx.CommitAsync(ct);
        }
        SmsSendResult result;
        try{result=await provider.SendOtpAsync(mobile,"341233",tokens,ct);}
        catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
        catch(Exception){result=new(false,"sms.ir",null,"sms_delivery_unknown");}
        db.ChangeTracker.Clear();
        await using var finish=await db.Database.BeginTransactionAsync(ct);
        var current=(await db.OutboxMessages.FromSqlInterpolated($"""
            SELECT * FROM moon.outbox_messages WHERE "Id"={message!.Id} FOR UPDATE
            """).ToListAsync(ct)).SingleOrDefault();
        if(current is null||current.LockedBy!=workerId||current.PublishedAtUtc is not null||current.DeadLetteredAtUtc is not null)return true;
        if(result.Accepted)
        {
            current.PublishedAtUtc=DateTimeOffset.UtcNow;current.LockedBy=null;current.LockedUntilUtc=null;current.LastError=null;
        }
        else if(result.ErrorCode=="sms_not_configured")
        {
            current.PublishAttempts=0;current.LockedBy=null;current.LockedUntilUtc=null;
            current.LastError="sms_not_configured";current.NextAttemptAtUtc=DateTimeOffset.UtcNow.AddMinutes(1);
        }
        else Terminal(current,"sms_delivery_unknown");
        await db.SaveChangesAsync(ct);await finish.CommitAsync(ct);return true;
    }
    private static void Terminal(OutboxMessage message,string reason)
    {
        message.DeadLetteredAtUtc=DateTimeOffset.UtcNow;message.LockedBy=null;message.LockedUntilUtc=null;message.LastError=reason;
    }
}
