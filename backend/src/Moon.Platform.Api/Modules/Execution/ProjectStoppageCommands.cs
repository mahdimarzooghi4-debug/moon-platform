using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Execution;

public sealed record StopProjectCommand(Guid ProjectId, Guid ExpectedVersionId, string ExpectedPlanDigest,
    Guid ExpectedAssociationId, string Reason, Guid CommandId, string? PublicNotice = null, bool PrivacyReviewed = false);
public sealed record VerifiedStoppageProof(string ActorSubject, Guid VersionId, string PlanDigest,
    Guid AssociationId, Guid OrganizationId, string EvidenceRef, Guid ApprovedStopReportRef,
    string ApprovedPublicReportDigest);
public sealed record StopProjectResult(string Code, Guid? StopAuditId = null);

// Trusted server adapter: authenticate the exact Aineh operation and acquire
// shared authority/execution/funding locks inside this transaction; verify
// current association and privacy-reviewed stoppage report.
public interface IProjectStoppageAdmission
{
    Task<VerifiedStoppageProof?> VerifyAsync(ClaimsPrincipal caller, StopProjectCommand command,
        MoonDbContext db,CancellationToken ct);
}

public sealed class StoredStoppageNoticeAdmission(IReportArtifactStore store, ReportArtifactIntakeOptions options)
    : IProjectStoppageAdmission
{
    public async Task<VerifiedStoppageProof?> VerifyAsync(ClaimsPrincipal caller, StopProjectCommand command,
        MoonDbContext db, CancellationToken ct)
    {
        var subject = caller.FindFirstValue("sub");
        var identity = new ReportIdentity(command.ProjectId, command.ExpectedVersionId, command.ExpectedPlanDigest, null);
        if (!command.PrivacyReviewed || string.IsNullOrWhiteSpace(command.PublicNotice)
            || string.IsNullOrWhiteSpace(subject) || options.MaxBytes <= 0
            || !ApprovedReportingBoundary.ValidIdentity(identity)) return null;

        byte[] bytes;
        try
        {
            var encoding = new UTF8Encoding(false, true);
            if (encoding.GetByteCount(command.PublicNotice) > options.MaxBytes) return null;
            bytes = encoding.GetBytes(command.PublicNotice);
        }
        catch (EncoderFallbackException) { return null; }

        var association = await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(row =>
            row.ProjectId == command.ProjectId && row.AssociationId == command.ExpectedAssociationId, ct);
        if (association is null) return null;
        var digest = Convert.ToHexStringLower(SHA256.HashData(bytes));
        try
        {
            await store.PutAsync(new(identity, command.CommandId, ReportArtifactKind.PublicRepresentation, digest), bytes, ct);
        }
        catch (Exception error) when (error is IOException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }

        return new(subject, identity.ApprovedVersionId, identity.PlanDigest, association.AssociationId,
            association.RegisteredOrganizationId, $"approved-stoppage-notice:{command.CommandId:D}", command.CommandId, digest);
    }
}

public sealed class ProjectStoppageCommands(MoonDbContext db,IProjectStoppageAdmission admission)
{
    public async Task<StopProjectResult> ExecuteAsync(ClaimsPrincipal caller,StopProjectCommand command,
        CancellationToken ct=default)
    {
        var subject=caller.FindFirstValue("sub");
        if(caller.Identity?.IsAuthenticated!=true || string.IsNullOrWhiteSpace(subject) || subject.Length>200
            || !caller.HasClaim("roles",SystemRoles.ProductOwner))
            return new("aineh_authority_required");
        if(command.ProjectId==Guid.Empty || command.ExpectedVersionId==Guid.Empty || command.ExpectedAssociationId==Guid.Empty
            || command.CommandId==Guid.Empty || string.IsNullOrWhiteSpace(command.Reason) || command.Reason.Length>4000
            || !ValidDigest(command.ExpectedPlanDigest))
            return new("invalid_stop_command");
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!await new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,"project.stop",ct))
            return new("aineh_authority_required");
        var proof=await admission.VerifyAsync(caller,command,db,ct);
        if(proof is null || proof.ActorSubject!=subject || string.IsNullOrWhiteSpace(proof.EvidenceRef)
            || proof.EvidenceRef.Length>200 || proof.ApprovedStopReportRef==Guid.Empty
            || !ValidDigest(proof.ApprovedPublicReportDigest))
            return new("stoppage_evidence_not_verified");
        if(!await ProjectOrganizationReviewEndpoints.HasAinehMembershipAsync(db,subject,ct)
            || await db.Organizations.AsNoTracking().CountAsync(o=>o.Type=="creative_house",ct)!=1)
            return new("aineh_authority_required");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\" = {command.ProjectId} FOR UPDATE",ct);
        var project=await db.Projects.AsNoTracking().SingleOrDefaultAsync(p=>p.Id==command.ProjectId,ct);
        if(project is null) return new("project_not_found");
        if(project.Status!=ProjectStatuses.Published || project.PublishedAtUtc is null)
            return new("project_not_published");
        var key=project.Id.ToString();
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.SubjectType=="project" && a.SubjectId==key
            && (a.Action=="execution.project.stopped" || a.Action=="execution.operational_closed"),ct)
            || await db.Set<ExecutionCloseout>().AsNoTracking().AnyAsync(x=>x.ProjectId==project.Id,ct))
            return new("project_already_closed");
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==project.Id
            && v.VersionNumber==project.CurrentVersionNumber,ct);
        var originalVersion=version;
        var redesign=await ShortfallRedesignCommands.ReadAsync(db,project.Id,ct);
        if(redesign.Code!="ok")return new(redesign.Code);
        if(redesign.Last?.Kind==ShortfallRedesignCommands.Approved)
            version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==project.Id
                &&v.Id==redesign.Last.VersionId,ct);
        if(version is null || originalVersion is null || version.Id!=command.ExpectedVersionId || proof.VersionId!=version.Id
            || !version.IsLocked || version.LockedAtUtc is null)
            return new("approved_plan_changed");
        var plan=CompleteProjectPlan.BuildReview(version);
        if(!plan.StructurallyComplete || plan.PlanDigest!=command.ExpectedPlanDigest || proof.PlanDigest!=plan.PlanDigest)
            return new("approved_plan_changed");
        var association=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(a=>a.ProjectId==project.Id,ct);
        if(association is null || association.AssociationId!=command.ExpectedAssociationId
            || association.AssociationId!=proof.AssociationId || association.RegisteredOrganizationId!=proof.OrganizationId
            || association.ReviewedVersionNumber!=originalVersion.VersionNumber)
            return new("current_association_not_verified");
        var correlation=command.CommandId.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.stop-command:" + correlation},0))",ct);
        if(await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.CorrelationId==correlation,ct))
            return new("command_already_recorded");

        var audit=new AuditWriter(db);
        var stopId=await audit.AppendAsync(new AuditWriteRequest(subject,"execution.project.stopped","project",key,correlation,
            OrganizationId:project.OrganizationId.ToString(),ProjectId:key,
            AfterJson:JsonSerializer.Serialize(new {VersionId=version.Id,PlanDigest=plan.PlanDigest,
                association.AssociationId,association.RegisteredOrganizationId,command.Reason,proof.EvidenceRef,
                proof.ApprovedStopReportRef,proof.ApprovedPublicReportDigest})),ct);
        await audit.AppendAsync(new AuditWriteRequest(subject,"execution.stoppage.publication_requested","project",key,correlation,
            OrganizationId:project.OrganizationId.ToString(),ProjectId:key,
            AfterJson:JsonSerializer.Serialize(new {StopAuditId=stopId,proof.ApprovedStopReportRef,proof.ApprovedPublicReportDigest})),ct);
        await tx.CommitAsync(ct);
        return new("applied",stopId);
    }

    private static bool ValidDigest(string? digest)=>digest is {Length:64}
        && digest.All(c=>c is >= '0' and <= '9' or >= 'a' and <= 'f');
}
