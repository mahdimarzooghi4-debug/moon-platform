using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed class SubmittedProjectDecisionAdmission : IInitialProjectDecisionAdmission
{
    public Task<bool> AuthorizeAsync(ClaimsPrincipal caller, InitialProjectDecisionCommand command,
        MoonDbContext db, CancellationToken ct) =>
        new ScopedCapabilityService(db).AuthorizeAinehAsync(caller,
            command.Decision == "APPROVE" ? "project.approve_assign" : "project.reject", ct);

    public async Task<string?> ConfirmNoHistoricalParticipationAsync(Guid projectId, MoonDbContext db, CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is null)
            return null;

        var awaitingInitialReview = await db.Projects.AsNoTracking().AnyAsync(project =>
            project.Id == projectId && project.Status == ProjectStatuses.Submitted
            && project.SubmittedAtUtc != null && project.ApprovedAtUtc == null
            && project.PublishedAtUtc == null && project.PublishedBySubject == null, ct);
        if (!awaitingInitialReview
            || await db.FundingCommitments.AsNoTracking().AnyAsync(item => item.ProjectId == projectId, ct)
            || await db.DirectFundingReceipts.AsNoTracking().AnyAsync(item => item.ProjectId == projectId, ct))
            return null;

        var projectKey = projectId.ToString();
        var events = await db.AuditEvents.AsNoTracking()
            .Where(item => item.SubjectType == "project" && item.SubjectId == projectKey
                && (item.Action == "project.submitted" || item.Action == "project.initial_approval"
                    || item.Action == "project.initial_rejection" || item.Action == "project.published"
                    || item.Action == ApprovedProjectPublication.RequestedAction
                    || item.Action == ApprovedProjectPublication.CompletedAction))
            .Select(item => new { item.Id, item.Action }).Take(2).ToListAsync(ct);
        return events.Count == 1 && events[0].Action == "project.submitted"
            ? $"initial-submission:{events[0].Id}" : null;
    }
}
