using System.Globalization;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record PublicApprovedReport(Guid ReportId, int? Stage, string Text, DateTimeOffset PublishedAtUtc);
public sealed record PublicLinkedReport(Guid ProjectId,string ProjectTitle,PublicApprovedReport Report);
public sealed record ReportPublicationResult(string Code);
internal sealed record ReportPublicationRequest(Guid ApprovalEventId, ReportIdentity Identity, Guid ReportId, string PublicDigest);
internal sealed record ReportPublicationCompletion(Guid RequestAuditId, Guid ApprovalEventId, Guid PublicationEventId,
    ReportIdentity Identity, Guid ReportId, string PublicDigest);

public sealed class ApprovedReportPublication(MoonDbContext db, IReportArtifactStore store)
{
    public const string RequestedAction = "execution.report.publication_requested";
    public const string CompletedAction = "execution.report.published";
    public const string SystemActor = "system:moon-report-publication";
    private const string RecordedAction = "execution.report.recorded";
    private sealed record Candidate(ReportIdentity Identity, AuditEvent Request, ApprovedReportEvent Approval,
        ApprovedReportEvent[] History, AuditEvent? Completion, string Text, string OrganizationKey);

    private static string Scope(ReportIdentity id) => id.ProjectId.ToString("D")+":"+
        (id.StageSequence?.ToString(CultureInfo.InvariantCulture)??"final");

    // No caller-supplied text or digest. Only a recorded approval intent is dispatchable.
    public async Task<ReportPublicationResult> PublishAsync(Guid requestAuditId, CancellationToken ct=default)
    {
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        try
        {
            var row=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==requestAuditId&&a.Action==RequestedAction,ct);
            if(row is null) return new("publication_request_missing");
            var request=ReadRequest(row);
            if(request is null) return new("publication_lineage_invalid");
            var id=request.Identity;
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT 1 FROM moon.projects WHERE \"Id\"={id.ProjectId} FOR UPDATE",ct);
            var candidate=await LoadAsync(id,ct);
            if(candidate is null||candidate.Request.Id!=requestAuditId)return new("publication_lineage_invalid");
            if(candidate.Completion is not null)return new("already_published");
            var approval=candidate.Approval;
            var published=new ApprovedReportEvent(Guid.NewGuid(),id,checked(approval.Revision+1),approval.EventId,
                ApprovedReportingBoundary.Published,approval.ReportId,approval.ReportDigest,SystemActor,
                "publication-request:"+requestAuditId.ToString("D"),PublicDigest:approval.PublicDigest);
            ApprovedReportingBoundary.Replay(id,candidate.History.Append(published));
            var audit=new AuditWriter(db);
            var key=id.ProjectId.ToString("D");
            await audit.AppendAsync(new AuditWriteRequest(SystemActor,RecordedAction,"approved_report",Scope(id),
                candidate.Request.CorrelationId,OrganizationId:candidate.OrganizationKey,ProjectId:key,
                AfterJson:JsonSerializer.Serialize(published)),ct);
            var completion=new ReportPublicationCompletion(requestAuditId,approval.EventId,published.EventId,id,
                approval.ReportId,approval.PublicDigest!);
            await audit.AppendAsync(new AuditWriteRequest(SystemActor,CompletedAction,"approved_report",Scope(id),
                candidate.Request.CorrelationId,OrganizationId:candidate.OrganizationKey,ProjectId:key,
                AfterJson:JsonSerializer.Serialize(completion)),ct);
            // The same public read model must be able to resolve the exact published bytes before commit.
            var confirmed=await LoadAsync(id,ct);
            if(confirmed?.Completion is null||confirmed.Text!=candidate.Text)return new("public_projection_not_confirmed");
            await tx.CommitAsync(ct);
            return new("published");
        }
        catch(Exception ex) when(ex is JsonException or InvalidOperationException or OverflowException
            or IOException or UnauthorizedAccessException or InvalidDataException or DecoderFallbackException)
        {
            return new("publication_evidence_unavailable");
        }
    }

    internal sealed record OrganizationStageReport(Guid ProjectId, Guid ReportId, Guid VersionId, int StageNumber,
        Guid ApprovalEventId, string Text, DateTimeOffset ApprovedAtUtc)
    {
        internal AinehStageReleaseRequests.RequestBinding Bind(ProjectReceivingOrganization assignment) =>
            new(ReportId, VersionId, StageNumber, ApprovalEventId, assignment.AssociationId, assignment.RegisteredOrganizationId);
    }

    internal async Task<IReadOnlyList<OrganizationStageReport>> ReadOrganizationStageReportsAsync(
        IEnumerable<Guid> projectIds, CancellationToken ct, Guid? reportId = null)
    {
        var ids = projectIds.ToHashSet();
        var keys = ids.Select(x => x.ToString("D")).ToArray();
        var requests = await db.AuditEvents.AsNoTracking()
            .Where(x => x.ProjectId != null && keys.Contains(x.ProjectId) && x.Action == RequestedAction)
            .ToListAsync(ct);
        var reports = new List<OrganizationStageReport>();
        foreach (var row in requests)
        {
            var request = ReadRequest(row);
            if (request?.Identity is not { StageSequence: int stage } identity || !ids.Contains(identity.ProjectId)
                || reportId.HasValue && request.ReportId != reportId.Value)
                continue;
            var candidate = await LoadAsync(identity, ct);
            if (candidate is null || candidate.Request.Id != row.Id)
                throw new InvalidDataException("Invalid approved stage report lineage.");
            reports.Add(new(identity.ProjectId, candidate.Approval.ReportId, identity.ApprovedVersionId, stage,
                candidate.Approval.EventId, candidate.Text, row.OccurredAtUtc));
        }
        return reports;
    }

    // A public read is fail-closed and exposes only the approved representation, never the private artifacts.
    public async Task<IReadOnlyList<PublicApprovedReport>?> ReadPublicAsync(Guid projectId,CancellationToken ct=default)
    {
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        if((await PublicProjectCatalog.ListAsync(db,projectId,ct)).Count!=1)return null;
        var key=projectId.ToString("D");
        var completions=await db.AuditEvents.AsNoTracking().Where(a=>a.ProjectId==key&&a.Action==CompletedAction).ToListAsync(ct);
        var result=new List<PublicApprovedReport>();
        var seen=new HashSet<ReportIdentity>();
        foreach(var row in completions)
        {
            var completion=JsonSerializer.Deserialize<ReportPublicationCompletion>(row.AfterJson??"null");
            if(completion?.Identity is not { } id||id.ProjectId!=projectId||!seen.Add(id))
                throw new InvalidDataException("Invalid report publication history.");
            var candidate=await LoadAsync(id,ct);
            if(candidate?.Completion?.Id!=row.Id)throw new InvalidDataException("Invalid report publication lineage.");
            result.Add(new(candidate.Approval.ReportId,id.StageSequence,candidate.Text,row.OccurredAtUtc));
        }
        await tx.CommitAsync(ct);
        return result.OrderBy(x=>x.Stage is null).ThenBy(x=>x.Stage).ToArray();
    }

    // A short public URL identifies a committed completion, never a draft or an approval intent.
    public async Task<PublicLinkedReport?> ReadLinkedReportAsync(Guid publicationId,CancellationToken ct=default)
    {
        if(publicationId==Guid.Empty)return null;
        await using var tx=await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead,ct);
        var row=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(a=>a.Id==publicationId&&a.Action==CompletedAction,ct);
        if(row is null)return null;
        var completion=JsonSerializer.Deserialize<ReportPublicationCompletion>(row.AfterJson??"null");
        if(completion?.Identity is not { } identity||!ApprovedReportingBoundary.ValidIdentity(identity))
            throw new InvalidDataException("Invalid report publication history.");
        var candidate=await LoadAsync(identity,ct);
        if(candidate?.Completion?.Id!=publicationId)throw new InvalidDataException("Invalid report publication lineage.");
        var title=await db.ProjectVersions.AsNoTracking().Where(v=>v.ProjectId==identity.ProjectId
            &&v.Id==identity.ApprovedVersionId).Select(v=>v.Title).SingleOrDefaultAsync(ct);
        if(string.IsNullOrWhiteSpace(title))throw new InvalidDataException("Public project title unavailable.");
        var result=new PublicLinkedReport(identity.ProjectId,title,
            new(candidate.Approval.ReportId,identity.StageSequence,candidate.Text,row.OccurredAtUtc));
        await tx.CommitAsync(ct);
        return result;
    }

    // Internal consumer must hold the project lock and revalidate the exact public representation.
    internal async Task<RecordedReportState?> VerifyPublishedAsync(Guid completionId, ReportIdentity identity, CancellationToken ct)
    {
        if(db.Database.CurrentTransaction is null)return null;
        var candidate=await LoadAsync(identity,ct);
        if(candidate?.Completion?.Id!=completionId)return null;
        return ApprovedReportingBoundary.Replay(identity,candidate.History);
    }

    private static ReportPublicationRequest? ReadRequest(AuditEvent row)
    {
        // Existing command serializes the outer identity member as lower case.
        using var doc=JsonDocument.Parse(row.AfterJson??"null");
        var json=doc.RootElement;
        if(json.ValueKind!=JsonValueKind.Object||json.EnumerateObject().Count()!=4
            ||json.EnumerateObject().Select(p=>p.Name).Distinct(StringComparer.Ordinal).Count()!=4
            ||!json.TryGetProperty("identity",out var identity))return null;
        var id=identity.Deserialize<ReportIdentity>();
        if(id is null||!ApprovedReportingBoundary.ValidIdentity(id)||row.SubjectType!="approved_report"
            ||row.SubjectId!=Scope(id)||row.ProjectId!=id.ProjectId.ToString("D")
            ||!json.TryGetProperty("ApprovalEventId",out var approval)||!approval.TryGetGuid(out var approvalId)
            ||!json.TryGetProperty("ReportId",out var report)||!report.TryGetGuid(out var reportId)
            ||!json.TryGetProperty("PublicDigest",out var digest)||digest.ValueKind!=JsonValueKind.String
            ||!ApprovedReportingBoundary.ValidDigest(digest.GetString())||approvalId==Guid.Empty||reportId==Guid.Empty)return null;
        return new(approvalId,id,reportId,digest.GetString()!);
    }

    private async Task<Candidate?> LoadAsync(ReportIdentity id,CancellationToken ct)
    {
        var key=id.ProjectId.ToString("D");
        var scope=Scope(id);
        var project=await db.Projects.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==id.ProjectId,ct);
        if(project is null||project.Status!=ProjectStatuses.Published||project.PublishedAtUtc is null
            ||(await PublicProjectCatalog.ListAsync(db,id.ProjectId,ct)).Count!=1)return null;
        var org=project.OrganizationId.ToString("D");
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==id.ProjectId
            &&v.VersionNumber==project.CurrentVersionNumber,ct);
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,id.ProjectId,ct);
        if(redesign.Code!="ok")return null;
        if(redesign.Last?.Kind==ShortfallRedesignCommands.Approved)
            version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==id.ProjectId&&v.Id==redesign.Last.VersionId,ct);
        if(version is null||version.Id!=id.ApprovedVersionId||!version.IsLocked||version.LockedAtUtc is null)return null;
        var plan=CompleteProjectPlan.BuildReview(version);
        if(!plan.StructurallyComplete||plan.PlanDigest!=id.PlanDigest||plan.Stages is null
            ||(id.StageSequence is int stage&&!plan.Stages.Any(s=>s.Number==stage)))return null;
        var starts=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="project"&&a.SubjectId==key
            &&a.Action=="execution.start.authorized").Take(2).ToListAsync(ct);
        if(starts.Count!=1||starts[0].ProjectId!=key||starts[0].OrganizationId!=org||!RecordedReportCommands.MatchesStart(starts[0],id))return null;
        var rows=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="approved_report"&&a.SubjectId==scope
            &&(a.Action==RecordedAction||a.Action==RequestedAction||a.Action==CompletedAction
            ||a.Action=="execution.report.public_draft_prepared"||a.Action==ProjectLifecyclePanelEndpoints.StageFindingsAction
            ||a.Action==FinalReportReview.FindingsAction)).ToListAsync(ct);
        if(rows.Any(a=>a.ProjectId!=key||a.OrganizationId!=org))return null;
        var requests=rows.Where(a=>a.Action==RequestedAction).ToArray();
        if(requests.Length!=1)return null;
        var request=ReadRequest(requests[0]);
        if(request is null||request.Identity!=id)return null;
        var records=new List<(AuditEvent Row,ApprovedReportEvent Event)>();
        foreach(var row in rows.Where(a=>a.Action==RecordedAction))
        {
            var e=JsonSerializer.Deserialize<ApprovedReportEvent>(row.AfterJson??"null");
            if(e is null||e.ActorSubject!=row.ActorSubject)return null;
            records.Add((row,e));
        }
        var history=records.Select(x=>x.Event).OrderBy(e=>e.Revision).ToArray();
        var state=ApprovedReportingBoundary.Replay(id,history);
        if(state.State is not (ApprovedReportingBoundary.Approved or ApprovedReportingBoundary.Published)
            ||state.ReportId!=request.ReportId||state.PublicDigest!=request.PublicDigest)return null;
        var approvalRow=records.SingleOrDefault(x=>x.Event.EventId==request.ApprovalEventId);
        var approval=approvalRow.Event;
        if(approval is null||approval.Kind!=ApprovedReportingBoundary.Approved||approval.ReportId!=request.ReportId
            ||approval.PublicDigest!=request.PublicDigest||approval.ActorSubject!=requests[0].ActorSubject
            ||approvalRow.Row.CorrelationId!=requests[0].CorrelationId||approvalRow.Row.Id==requests[0].Id
            ||!Guid.TryParseExact(requests[0].CorrelationId,"D",out var approvalCommand)||approvalCommand==Guid.Empty)return null;
        var submitted=history.SingleOrDefault(e=>e.EventId==approval.PreviousEventId);
        if(submitted is null||submitted.Kind!=ApprovedReportingBoundary.Submitted)return null;
        var prefix=id.StageSequence is null?FinalReportEvidenceManifest.ReferencePrefix:StageEvidenceManifest.ReferencePrefix;
        if(!submitted.EvidenceRef.StartsWith(prefix,StringComparison.Ordinal))return null;
        var manifestDigest=submitted.EvidenceRef[prefix.Length..];
        if(!ApprovedReportingBoundary.ValidDigest(manifestDigest))return null;
        var parts=approval.EvidenceRef.Split(':');
        if(parts.Length!=3||parts[0]!=(id.StageSequence is null?"final-review":"stage-review")
            ||!Guid.TryParseExact(parts[1],"D",out var findingId)||!Guid.TryParseExact(parts[2],"D",out var draftId))return null;
        var findingAction=id.StageSequence is null?FinalReportReview.FindingsAction:ProjectLifecyclePanelEndpoints.StageFindingsAction;
        var findings=rows.Where(a=>a.Action==findingAction&&a.CorrelationId==findingId.ToString("D")).ToArray();
        var drafts=rows.Where(a=>a.Action=="execution.report.public_draft_prepared"&&a.CorrelationId==draftId.ToString("D")).ToArray();
        if(findings.Length!=1||drafts.Length!=1||findings[0].ActorSubject!=approval.ActorSubject
            ||drafts[0].ActorSubject!=approval.ActorSubject)return null;
        if(id.StageSequence is null)
        {
            var f=JsonSerializer.Deserialize<FinalFindingsReceipt>(findings[0].AfterJson??"null");
            if(f is null||f.FindingId!=findingId||f.Identity!=id||f.ReportId!=approval.ReportId||f.ReportDigest!=approval.ReportDigest
                ||f.Revision!=submitted.Revision||f.SubmissionEventId!=submitted.EventId||f.ManifestDigest!=manifestDigest
                ||f.ReviewerSubject!=approval.ActorSubject||f.Findings?.AllReviewed()!=true)return null;
            var closures=await db.AuditEvents.AsNoTracking().Where(a=>a.SubjectType=="project"&&a.SubjectId==key
                &&a.Action=="execution.operational_closed").Take(2).ToListAsync(ct);
            if(closures.Count!=1||closures[0].ProjectId!=key||closures[0].OrganizationId!=org
                ||closures[0].CorrelationId!=requests[0].CorrelationId||closures[0].ActorSubject!=approval.ActorSubject)return null;
            using var close=JsonDocument.Parse(closures[0].AfterJson??"null");
            if(!close.RootElement.TryGetProperty("ApprovalEventId",out var closeApproval)||!closeApproval.TryGetGuid(out var closeId)
                ||closeId!=approval.EventId||!close.RootElement.TryGetProperty("identity",out var closeIdentity)
                ||closeIdentity.Deserialize<ReportIdentity>()!=id||!close.RootElement.TryGetProperty("ReportId",out var closeReport)
                ||!closeReport.TryGetGuid(out var closeReportId)||closeReportId!=approval.ReportId)return null;
        }
        else
        {
            var f=JsonSerializer.Deserialize<StageFindingsReceipt>(findings[0].AfterJson??"null");
            if(f is null||f.FindingId!=findingId||f.Identity!=id||f.ReportId!=approval.ReportId||f.ReportDigest!=approval.ReportDigest
                ||f.Revision!=submitted.Revision||f.SubmissionEventId!=submitted.EventId||f.ManifestDigest!=manifestDigest
                ||f.ReviewerSubject!=approval.ActorSubject||!f.EvidenceComplete||!f.ObligationsFulfilled||!f.KpisAchieved
                ||string.IsNullOrWhiteSpace(f.EvidenceFinding)||string.IsNullOrWhiteSpace(f.ObligationFinding)||string.IsNullOrWhiteSpace(f.KpiFinding))return null;
        }
        var draft=JsonSerializer.Deserialize<PreparedReportPublicDraft>(drafts[0].AfterJson??"null");
        if(draft is null||draft.Identity!=id||draft.ReportId!=approval.ReportId||draft.ReportDigest!=approval.ReportDigest
            ||draft.Revision!=submitted.Revision||draft.PublicDigest!=approval.PublicDigest)return null;
        var bytes=await store.ReadVerifiedAsync(new(id,approval.ReportId,ReportArtifactKind.PublicRepresentation,request.PublicDigest),ct);
        var text=new UTF8Encoding(false,true).GetString(bytes);
        if(string.IsNullOrWhiteSpace(text))return null;
        var completions=rows.Where(a=>a.Action==CompletedAction).ToArray();
        if(state.State==ApprovedReportingBoundary.Approved)
        {
            if(completions.Length!=0||state.LastEventId!=approval.EventId)return null;
            return new(id,requests[0],approval,history,null,text,org);
        }
        if(completions.Length!=1)return null;
        var completion=JsonSerializer.Deserialize<ReportPublicationCompletion>(completions[0].AfterJson??"null");
        var published=records.Single(x=>x.Event.EventId==state.LastEventId);
        if(completion!=new ReportPublicationCompletion(requests[0].Id,approval.EventId,published.Event.EventId,id,approval.ReportId,request.PublicDigest)
            ||published.Event.Kind!=ApprovedReportingBoundary.Published||published.Event.PreviousEventId!=approval.EventId
            ||published.Event.ActorSubject!=SystemActor||completions[0].ActorSubject!=SystemActor
            ||published.Event.EvidenceRef!="publication-request:"+requests[0].Id.ToString("D")
            ||published.Row.CorrelationId!=requests[0].CorrelationId||completions[0].CorrelationId!=requests[0].CorrelationId)return null;
        return new(id,requests[0],approval,history,completions[0],text,org);
    }
}
