using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Projects;

// Disabled unless explicitly enabled for an authorized release. Durable intent
// remains in the approval transaction even if publication is unavailable.
public sealed class ApprovedProjectPublicationWorker(IServiceScopeFactory scopes,
    ILogger<ApprovedProjectPublicationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await DispatchPendingAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogError(ex, "Automatic project publication polling failed"); }

            try { await Task.Delay(TimeSpan.FromSeconds(5), stoppingToken); }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        Guid[] candidates;
        await using (var scope = scopes.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<MoonDbContext>();
            candidates = await db.Projects.AsNoTracking().Where(p => p.Status == ProjectStatuses.Approved
                && db.AuditEvents.Any(a => a.SubjectType == "project" && a.SubjectId == p.Id.ToString()
                    && a.ProjectId == a.SubjectId && a.Action == ApprovedProjectPublication.RequestedAction))
                .OrderBy(p => p.ApprovedAtUtc).ThenBy(p => p.Id).Select(p => p.Id).ToArrayAsync(ct);
        }

        foreach (var id in candidates)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var result = await scope.ServiceProvider.GetRequiredService<ApprovedProjectPublication>().PublishAsync(id, ct);
                if (result.Code is not ("published" or "already_published"))
                    logger.LogWarning("Automatic project publication blocked for {ProjectId}: {Code}", id, result.Code);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex) { logger.LogError(ex, "Automatic project publication failed for {ProjectId}", id); }
        }
    }
}
