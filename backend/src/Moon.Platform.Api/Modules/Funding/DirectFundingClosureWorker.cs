using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Funding;

public sealed class DirectFundingClosureWorker(IServiceScopeFactory scopes, ILogger<DirectFundingClosureWorker> logger)
    : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));
        do
        {
            try { await CloseEligibleProjectsAsync(stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { return; }
            catch (Exception error) { logger.LogError(error, "Funding closure polling failed."); }
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    public async Task CloseEligibleProjectsAsync(CancellationToken ct)
    {
        Guid[] ids;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MoonDbContext>();
            if (Admission(scope.ServiceProvider) is null) return;
            ids = await db.Projects.AsNoTracking().Where(project => project.Status == ProjectStatuses.Published
                && project.PublishedBySubject == ApprovedProjectPublication.SystemActor
                && !db.AuditEvents.Any(row => row.SubjectType == "project" && row.ProjectId == project.Id.ToString()
                    && row.SubjectId == row.ProjectId && (row.Action == DirectFundingClosure.Action
                        || row.Action == "execution.start.authorized" || row.Action == "execution.project.stopped"
                        || row.Action == "execution.operational_closed")))
                .OrderBy(project => project.PublishedAtUtc).ThenBy(project => project.Id)
                .Select(project => project.Id).ToArrayAsync(ct);
        }

        foreach (var id in ids)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var services = scope.ServiceProvider;
                var admission = Admission(services);
                if (admission is null) return;
                var db = services.GetRequiredService<MoonDbContext>();
                await new DirectFundingClosure(db, admission, services.GetService<TimeProvider>()).CloseAsync(id, ct);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception error) { logger.LogError(error, "Funding closure failed for project {ProjectId}.", id); }
        }
    }

    private static IDirectFundingClosureAdmission? Admission(IServiceProvider services)
    {
        var sources = services.GetServices<IDirectFundingClosureAdmission>().Take(2).ToArray();
        return sources is { Length: 1 } ? sources[0] : null;
    }
}
