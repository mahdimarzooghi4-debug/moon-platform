using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ProjectOrganizationCandidate(Guid OrganizationId, string Name);
public sealed record LegacyParticipationEvidence(bool HasCommitments, bool HasPaymentRecords,
    bool HasVerifiedStateOrTimestamp, bool HasReconciledStateOrTimestamp);
public sealed record RecordedReceivingOrganization(Guid AssociationId, Guid RegisteredOrganizationId, int ReviewedVersionNumber);
public sealed record ProjectOrganizationReviewView(Guid ProjectId, Guid StartupOrganizationId, string ProjectStatus,
    IReadOnlyList<ProjectOrganizationCandidate> Candidates, LegacyParticipationEvidence LegacyEvidence,
    bool AssignmentEnabled, RecordedReceivingOrganization? RecordedAssociation = null);

public static class ProjectOrganizationReviewEndpoints
{
    public static void MapProjectOrganizationReviewEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/creative-house/project-organization-review/{projectId:guid}", ReadAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapGet("/api/v1/creative-house/dashboard", AinehDashboardEndpoints.ReadAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
        endpoints.MapGet("/api/v1/creative-house/project-review-queue", AinehProjectReviewQueueEndpoints.ListAsync)
            .RequireAuthorization(ProjectPolicies.Publisher);
    }

    internal static async Task<bool> HasAinehMembershipAsync(MoonDbContext db, string subject, CancellationToken ct)
    {
        return await (
            from user in db.Users.AsNoTracking()
            join membership in db.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join house in db.Organizations.AsNoTracking() on membership.OrganizationId equals house.Id
            join role in db.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == subject && user.IsActive && membership.IsActive
                && house.Type == "creative_house" && house.Status == "active"
                && role.Id == SystemRoles.ProductOwnerId && role.Code == SystemRoles.ProductOwner
            select membership.Id).AnyAsync(ct);
    }

    public static async Task<IResult> ReadAsync(Guid projectId, ClaimsPrincipal principal, HttpContext http,
        MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        var subject = principal.FindFirstValue("sub");
        if (principal.Identity?.IsAuthenticated != true || string.IsNullOrWhiteSpace(subject)
            || !principal.HasClaim("roles", SystemRoles.ProductOwner))
            return Results.Forbid();

        await using var tx = await db.Database.BeginTransactionAsync(System.Data.IsolationLevel.RepeatableRead, ct);
        // Existing product_owner claim plus current persisted creative-house membership.
        // No evaluator, startup, organization or system-admin override.
        var authorized = await HasAinehMembershipAsync(db, subject, ct);
        if (!authorized) return Results.Forbid();

        // The existing Project.OrganizationId identifies the project-owning startup.
        // Do not reinterpret it as the funding-receiving organization.
        var project = await (
            from p in db.Projects.AsNoTracking()
            join owner in db.Organizations.AsNoTracking() on p.OrganizationId equals owner.Id
            where p.Id == projectId && owner.Type == "startup"
            select new { p.Id, p.OrganizationId, p.Status }).SingleOrDefaultAsync(ct);
        if (project is null) return Results.NotFound();

        var candidates = await db.Organizations.AsNoTracking()
            .Where(x => x.Status == "active" && (x.Type == "supervisor" || x.Type == "emdad"))
            .OrderBy(x => x.Name).ThenBy(x => x.Id)
            .Select(x => new ProjectOrganizationCandidate(x.Id, x.Name)).ToListAsync(ct);
        var commitments = db.FundingCommitments.AsNoTracking().Where(x => x.ProjectId == projectId);
        var payments = from p in db.FundingPayments.AsNoTracking()
                       join c in commitments on p.CommitmentId equals c.Id
                       select p;
        var evidence = new LegacyParticipationEvidence(
            await commitments.AnyAsync(ct),
            await payments.AnyAsync(ct),
            await payments.AnyAsync(x => x.Status == PaymentStatuses.Verified || x.Status == PaymentStatuses.Reconciled
                || x.VerifiedAtUtc != null, ct),
            await commitments.AnyAsync(x => x.Status == CommitmentStatuses.Reconciled || x.ReconciledAtUtc != null, ct)
                || await payments.AnyAsync(x => x.Status == PaymentStatuses.Reconciled || x.ReconciledAtUtc != null, ct));
        var association = await db.ProjectReceivingOrganizations.AsNoTracking().Where(x => x.ProjectId == projectId)
            .Select(x => new RecordedReceivingOrganization(x.AssociationId, x.RegisteredOrganizationId, x.ReviewedVersionNumber))
            .SingleOrDefaultAsync(ct);
        await tx.CommitAsync(ct);
        // This is observed historical evidence, not a lock decision, assignment
        // permission, official account verification, or proof of absence of money.
        return Results.Ok(new ProjectOrganizationReviewView(project.Id, project.OrganizationId, project.Status,
            candidates, evidence, AssignmentEnabled: false, RecordedAssociation: association));
    }
}
