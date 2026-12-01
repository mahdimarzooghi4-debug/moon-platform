using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Execution;

// A private delivery obligation, not contact resolution, authorization to send,
// provider acceptance or delivery. This event must never go to the generic broker.
public sealed record ReportSmsObligation(Guid PublicationAuditId, ReportIdentity Identity, Guid ReportId,
    string PublicDigest, Guid ContributorRef, string ContributorKind, Guid FundingClosureAuditId);
public sealed record ReportNotificationPreparationResult(string Code, int Count=0);
public sealed record ReportNotificationBatch(Guid PublicationAuditId, Guid ReportId, Guid FundingClosureAuditId, int Count);

public static class ReportNotificationNotice
{
    public const string EventType="ApprovedReportSmsRequested";
    public static string RelativeLink(Guid projectId,Guid reportId)=>
        $"/projects/{projectId:D}#report-{reportId:D}";

    public static OutboxWriteRequest Create(ReportSmsObligation value,DateTimeOffset occurred)
    {
        if(value.Identity is null||!ApprovedReportingBoundary.ValidIdentity(value.Identity)
            ||value.PublicationAuditId==Guid.Empty||value.ReportId==Guid.Empty||value.ContributorRef==Guid.Empty
            ||value.FundingClosureAuditId==Guid.Empty||!ApprovedReportingBoundary.ValidDigest(value.PublicDigest)
            ||value.ContributorKind is not ("COMPANY" or "INDIVIDUAL"))
            throw new ArgumentException("Invalid report notification obligation.",nameof(value));
        return new(EventType,"approved_report",value.ReportId.ToString("D"),
            $"{EventType}:{value.Identity.ProjectId:D}:{value.ReportId:D}:{value.ContributorKind}:{value.ContributorRef:D}",
            JsonSerializer.Serialize(value),value.PublicationAuditId.ToString("D"),occurred);
    }

    // All receipt rows must reconcile to exact immutable financial history.
    // No representative, phone, or notification consent is inferred here.
    internal static IReadOnlyList<(Guid Ref,string Kind)>? Contributors(DirectFundingClosureRecord closure,
        IReadOnlyList<DirectFundingReceipt> receipts,IReadOnlyList<AuditEvent> audits)
    {
        if(closure.ReceivedRial<=0||receipts.Count==0||receipts.Sum(r=>(decimal)r.AmountRial)!=closure.ReceivedRial
            ||receipts.Select(r=>r.Id).Distinct().Count()!=receipts.Count
            ||receipts.Select(r=>r.TransactionFingerprint).Distinct(StringComparer.Ordinal).Count()!=receipts.Count
            ||audits.Count!=receipts.Count)return null;
        foreach(var r in receipts)
        {
            if(r.Id==Guid.Empty||r.ProjectId!=closure.ProjectId||r.ProjectVersionId!=closure.VersionId
                ||r.AssociationId!=closure.AssociationId||r.OrganizationId!=closure.OrganizationId
                ||r.ContributorRef==Guid.Empty||r.ContributorKind is not ("COMPANY" or "INDIVIDUAL")
                ||r.AmountRial<=0||r.ReceivedAtUtc>=closure.FundingClosesAtUtc||r.CommandId==Guid.Empty
                ||r.AccountRef==Guid.Empty||r.AccountVerificationEventId==Guid.Empty
                ||!ApprovedReportingBoundary.ValidDigest(r.TransactionFingerprint)||string.IsNullOrWhiteSpace(r.ActorSubject)
                ||string.IsNullOrWhiteSpace(r.EvidenceRef)||string.IsNullOrWhiteSpace(r.ReconciliationEvidenceRef))return null;
            var matching=audits.Where(a=>a.SubjectId==r.Id.ToString("D")).ToArray();
            if(matching.Length!=1)return null;
            var a=matching[0];
            if(a.Action!="funding.direct_receipt.reconciled"||a.SubjectType!="direct_receipt"
                ||a.ProjectId!=r.ProjectId.ToString("D")||a.OrganizationId!=r.OrganizationId.ToString("D")
                ||a.ActorSubject!=r.ActorSubject||a.CorrelationId!=r.CommandId.ToString("D"))return null;
            var evidence=JsonSerializer.Deserialize<ReceiptAudit>(a.AfterJson??"null");
            if(evidence!=new ReceiptAudit(r.Id,r.ProjectVersionId,r.AssociationId,r.AccountVerificationEventId,r.AmountRial,r.ReceivedAtUtc))return null;
        }
        return receipts.Select(r=>(r.ContributorRef,r.ContributorKind)).Distinct().OrderBy(x=>x.ContributorKind,StringComparer.Ordinal)
            .ThenBy(x=>x.ContributorRef).ToArray();
    }

    private sealed record ReceiptAudit(Guid Id,Guid ProjectVersionId,Guid AssociationId,Guid AccountVerificationEventId,
        long AmountRial,DateTimeOffset ReceivedAtUtc);
}

public sealed class ReportNotificationPreparation(MoonDbContext db,ApprovedReportPublication publication)
{
    public const string PreparedAction="execution.report.notifications_prepared";
    private const string Actor="system:moon-report-notification-preparation";

    // Separate from publication: unavailable financial evidence never suppresses
    // publication, and no notification is created before verified publication.
    public async Task<ReportNotificationPreparationResult> PrepareAsync(Guid completionId,CancellationToken ct=default)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        try
        {
            var completionRow=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==completionId
                &&a.Action==ApprovedReportPublication.CompletedAction,ct);
            if(completionRow is null)return new("publication_not_verified");
            var completion=JsonSerializer.Deserialize<ReportPublicationCompletion>(completionRow.AfterJson??"null");
            if(completion?.Identity is not { } id||!ApprovedReportingBoundary.ValidIdentity(id))return new("publication_not_verified");
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={id.ProjectId} FOR UPDATE",ct);
            var published=await publication.VerifyPublishedAsync(completionId,id,ct);
            if(published is null||published.State!=ApprovedReportingBoundary.Published||published.ReportId!=completion.ReportId
                ||published.PublicDigest!=completion.PublicDigest)return new("publication_not_verified");
            var key=id.ProjectId.ToString("D");
            var closure=await DirectFundingClosure.ReadCurrentAsync(db,id.ProjectId,ct);
            if(closure.Code!="already_closed"||closure.AuditId is not Guid closureId||closure.Closure is not { } financial
                ||financial.Outcome is not (DirectFundingClosure.Full or DirectFundingClosure.Shortfall))
                return new("contributor_history_unverified");
            var starts=await db.AuditEvents.AsNoTracking().Where(a=>a.ProjectId==key&&a.SubjectType=="project"
                &&a.SubjectId==key&&a.Action=="execution.start.authorized").Take(2).ToListAsync(ct);
            if(starts.Count!=1||!RecordedReportCommands.MatchesStart(starts[0],id)
                ||starts[0].OrganizationId!=completionRow.OrganizationId)return new("contributor_history_unverified");
            using(var start=JsonDocument.Parse(starts[0].AfterJson??"null"))
            {
                if(!start.RootElement.TryGetProperty("FundingClosureAuditId",out var property)||!property.TryGetGuid(out var startClosure)
                    ||startClosure!=closureId)return new("contributor_history_unverified");
            }
            var receipts=await db.DirectFundingReceipts.AsNoTracking().Where(r=>r.ProjectId==id.ProjectId).ToListAsync(ct);
            var audits=await db.AuditEvents.AsNoTracking().Where(a=>a.ProjectId==key&&a.Action=="funding.direct_receipt.reconciled").ToListAsync(ct);
            var contributors=ReportNotificationNotice.Contributors(financial,receipts,audits);
            if(contributors is null)return new("contributor_history_unverified");
            var batch=new ReportNotificationBatch(completionId,completion.ReportId,closureId,contributors.Count);
            var subject=completionId.ToString("D");
            var markers=await db.AuditEvents.AsNoTracking().Where(a=>a.Action==PreparedAction&&a.SubjectId==subject).Take(2).ToListAsync(ct);
            if(markers.Count>1||markers.Any(a=>a.SubjectType!="report_publication"||a.ProjectId!=key
                ||a.OrganizationId!=completionRow.OrganizationId||a.ActorSubject!=Actor||a.CorrelationId!=subject
                ||JsonSerializer.Deserialize<ReportNotificationBatch>(a.AfterJson??"null")!=batch))
                return new("notification_history_invalid");
            var writer=new OutboxWriter(db);
            foreach(var contributor in contributors)
            {
                var obligation=new ReportSmsObligation(completionId,id,completion.ReportId,completion.PublicDigest,
                    contributor.Ref,contributor.Kind,closureId);
                var request=ReportNotificationNotice.Create(obligation,completionRow.OccurredAtUtc);
                var existing=await db.OutboxMessages.AsNoTracking().SingleOrDefaultAsync(x=>x.DeduplicationKey==request.DeduplicationKey,ct);
                if(existing is not null)
                {
                    if(existing.EventType!=request.EventType||existing.AggregateType!=request.AggregateType
                        ||existing.AggregateId!=request.AggregateId||existing.CorrelationId!=request.CorrelationId
                        ||JsonSerializer.Deserialize<ReportSmsObligation>(existing.PayloadJson)!=obligation)
                        return new("notification_history_invalid");
                }
                else
                {
                    if(markers.Count!=0)return new("notification_history_invalid");
                    await writer.EnqueueAsync(request,ct);
                }
            }
            if(markers.Count==0)
                await new AuditWriter(db).AppendAsync(new AuditWriteRequest(Actor,PreparedAction,"report_publication",subject,subject,
                    OrganizationId:completionRow.OrganizationId,ProjectId:key,AfterJson:JsonSerializer.Serialize(batch)),ct);
            await tx.CommitAsync(ct);
            return new(markers.Count==0?"prepared":"already_prepared",contributors.Count);
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or OverflowException or IOException
            or UnauthorizedAccessException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            return new("notification_evidence_unavailable");
        }
    }
}

public sealed class ReportNotificationPreparationWorker(IServiceScopeFactory scopes,
    ILogger<ReportNotificationPreparationWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try { await DispatchPendingAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception) { logger.LogError("Report notification preparation failed."); }
            try { await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        Guid[] ids;
        await using(var scope=scopes.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
            ids=await db.AuditEvents.AsNoTracking().Where(a=>a.Action==ApprovedReportPublication.CompletedAction
                &&!db.AuditEvents.Any(p=>p.Action==ReportNotificationPreparation.PreparedAction&&p.SubjectId==a.Id.ToString()))
                .OrderBy(a=>a.OccurredAtUtc).ThenBy(a=>a.Id).Select(a=>a.Id).ToArrayAsync(ct);
        }
        foreach(var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var result=await scope.ServiceProvider.GetRequiredService<ReportNotificationPreparation>().PrepareAsync(id,ct);
                if(result.Code is not ("prepared" or "already_prepared"))
                    logger.LogWarning("Report notification preparation blocked for {PublicationId}: {Code}",id,result.Code);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested){throw;}
            catch(Exception){logger.LogError("Report notification preparation failed for {PublicationId}.",id);}
        }
    }
}
