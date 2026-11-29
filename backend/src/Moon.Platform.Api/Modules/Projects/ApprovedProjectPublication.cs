using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ApprovedProjectPublicationResult(string Code,DateTimeOffset? PublishedAtUtc=null);

// Publication is the public catalog transaction, not financial opening.
// No additional human approval is required after the exact Aineh decision.
public sealed class ApprovedProjectPublication(MoonDbContext db)
{
    public const string CompletedAction="project.publication_completed";
    public const string RequestedAction="project.publication_requested";
    public const string SystemActor="system:moon-project-publication";

    public async Task<ApprovedProjectPublicationResult> PublishAsync(Guid projectId,CancellationToken ct=default)
    {
        if(projectId==Guid.Empty) return new("invalid_project");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE",ct);
        var project=await db.Projects.SingleOrDefaultAsync(x=>x.Id==projectId,ct);
        if(project is null) return new("project_not_found");
        await db.Entry(project).ReloadAsync(ct);
        var key=project.Id.ToString();
        var events=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="project" && x.SubjectId==key &&
            (x.Action=="project.initial_approval" || x.Action==RequestedAction || x.Action==CompletedAction
             || x.Action=="project.initial_rejection" || x.Action=="project.submitted" || x.Action=="project.published"))
            .ToListAsync(ct);
        if(project.Status==ProjectStatuses.Published)
        {
            var completions=events.Where(x=>x.Action==CompletedAction).ToArray();
            return completions.Length==1 && project.PublishedAtUtc is not null
                && completions[0].ActorSubject==SystemActor && project.PublishedBySubject==SystemActor
                ? new("already_published",project.PublishedAtUtc) : new("publication_history_unverified");
        }
        if(project.Status!=ProjectStatuses.Approved || project.ApprovedAtUtc is null ||
            project.PublishedAtUtc is not null || project.PublishedBySubject is not null)
            return new("project_not_approved");
        if(events.Any(x=>x.Action is CompletedAction or "project.initial_rejection" or "project.published")
            || await db.ProjectDecisions.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct)
            || await db.FundingCommitments.AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct))
            return new("publication_history_unverified");
        var approvals=events.Where(x=>x.Action=="project.initial_approval").ToArray();
        var requests=events.Where(x=>x.Action==RequestedAction).ToArray();
        var submissions=events.Where(x=>x.Action=="project.submitted").ToArray();
        if(approvals.Length!=1 || requests.Length!=1) return new("publication_request_ambiguous");
        var approval=approvals[0];var request=requests[0];
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(x=>
            x.ProjectId==projectId && x.VersionNumber==project.CurrentVersionNumber,ct);
        var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(version is null || !version.IsLocked || version.LockedAtUtc is null || association is null
            || association.ReviewedVersionNumber!=version.VersionNumber || association.AssociationId==Guid.Empty)
            return new("publication_baseline_unverified");
        var plan=CompleteProjectPlan.BuildReview(version);
        if(!plan.StructurallyComplete || plan.PlanDigest is null) return new("publication_baseline_unverified");
        if(ProjectSubmissionEvidence.Blocker(submissions,projectId,project.OrganizationId,plan) is not null)
            return new("publication_submission_unverified");
        if(!Matches(approval,request,submissions[0],project,version,association,plan.PlanDigest))
            return new("publication_lineage_mismatch");
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.organizations WHERE \"Id\"={project.OrganizationId} FOR UPDATE",ct);
        if(!await db.Organizations.AsNoTracking().AnyAsync(x=>x.Id==project.OrganizationId && x.Type=="startup" && x.Status=="active",ct))
            return new("startup_owner_not_active");
        project.Status=ProjectStatuses.Published;
        // PostgreSQL stores microsecond precision; compare the same exact instant.
        var now=DateTimeOffset.UtcNow;
        project.PublishedAtUtc=new DateTimeOffset(now.Ticks-now.Ticks%10,TimeSpan.Zero);
        project.PublishedBySubject=SystemActor;
        await db.SaveChangesAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(SystemActor,CompletedAction,"project",key,
            approval.CorrelationId,OrganizationId:project.OrganizationId.ToString(),ProjectId:key,
            BeforeJson:JsonSerializer.Serialize(new {Status=ProjectStatuses.Approved}),
            AfterJson:JsonSerializer.Serialize(new {project.Status,project.PublishedAtUtc,VersionId=version.Id,
                PlanDigest=plan.PlanDigest,association.AssociationId,ApprovalAuditId=approval.Id,RequestAuditId=request.Id})),ct);
        var cards=await PublicProjectCatalog.ListAsync(db,projectId,ct);
        if(cards.Count!=1 || cards[0].ProjectId!=projectId || cards[0].PublishedAtUtc!=project.PublishedAtUtc
            || cards[0].IsClosed || cards[0].RaisedMinor is not null)
        {
            await tx.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return new("public_projection_not_confirmed");
        }
        await tx.CommitAsync(ct);
        return new("published",project.PublishedAtUtc);
    }

    private static bool Matches(AuditEvent approval,AuditEvent request,AuditEvent submission,Project project,
        ProjectVersion version,ProjectReceivingOrganization association,string digest)
    {
        var key=project.Id.ToString();var org=project.OrganizationId.ToString();
        if(approval.Id==Guid.Empty || request.Id==Guid.Empty || approval.Id==request.Id
            || approval.ProjectId!=key || request.ProjectId!=key || approval.OrganizationId!=org || request.OrganizationId!=org
            || string.IsNullOrWhiteSpace(approval.ActorSubject) || request.ActorSubject!=approval.ActorSubject
            || association.SelectedBySubject!=approval.ActorSubject || !Guid.TryParse(approval.CorrelationId,out var command)
            || command==Guid.Empty || request.CorrelationId!=approval.CorrelationId || association.CorrelationId!=approval.CorrelationId)
            return false;
        try
        {
            using var a=JsonDocument.Parse(approval.AfterJson??"null");using var r=JsonDocument.Parse(request.AfterJson??"null");
            var x=a.RootElement;var y=r.RootElement;
            if(!UniqueObject(x)||!UniqueObject(y))return false;
            return Text(x,"Status")==ProjectStatuses.Approved && Id(x,"VersionId")==version.Id
                && Id(y,"VersionId")==version.Id && Text(x,"PlanDigest")==digest && Text(y,"PlanDigest")==digest
                && Id(x,"AssociationId")==association.AssociationId && Id(y,"AssociationId")==association.AssociationId
                && Id(x,"ReceivingOrganizationId")==association.RegisteredOrganizationId
                && Id(x,"SubmissionAuditId")==submission.Id && !string.IsNullOrWhiteSpace(Text(x,"FinancialEvidenceRef"))
                && x.TryGetProperty("VersionNumber",out var n) && n.ValueKind==JsonValueKind.Number
                && n.TryGetInt32(out var number) && number==version.VersionNumber;
        }
        catch(JsonException){return false;}
    }
    private static bool UniqueObject(JsonElement e)=>e.ValueKind==JsonValueKind.Object
        && e.EnumerateObject().GroupBy(p=>p.Name,StringComparer.Ordinal).All(g=>g.Count()==1);
    private static string? Text(JsonElement e,string name)=>e.TryGetProperty(name,out var v)&&v.ValueKind==JsonValueKind.String?v.GetString():null;
    private static Guid? Id(JsonElement e,string name)=>Guid.TryParse(Text(e,name),out var value)?value:null;
}
