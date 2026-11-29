using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Projects;

// Disabled unless explicitly enabled for an authorized release. Durable intent
// remains in the approval transaction even if publication is unavailable.
public sealed class ApprovedProjectPublicationWorker(IServiceScopeFactory scopes,
    ILogger<ApprovedProjectPublicationWorker> logger):BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try
            {
                Guid[] candidates;
                await using(var scope=scopes.CreateAsyncScope())
                {
                    var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
                    candidates=await db.Projects.AsNoTracking().Where(p=>p.Status==ProjectStatuses.Approved
                        && db.AuditEvents.Any(a=>a.SubjectType=="project" && a.SubjectId==p.Id.ToString()
                            && a.Action==ApprovedProjectPublication.RequestedAction))
                        .OrderBy(p=>p.ApprovedAtUtc).ThenBy(p=>p.Id).Select(p=>p.Id).ToArrayAsync(stoppingToken);
                }
                foreach(var id in candidates)
                {
                    stoppingToken.ThrowIfCancellationRequested();
                    try
                    {
                        await using var scope=scopes.CreateAsyncScope();
                        var result=await scope.ServiceProvider.GetRequiredService<ApprovedProjectPublication>()
                            .PublishAsync(id,stoppingToken);
                        if(result.Code is not ("published" or "already_published"))
                            logger.LogWarning("Automatic project publication blocked for {ProjectId}: {Code}",id,result.Code);
                    }
                    catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){throw;}
                    catch(Exception ex){logger.LogError(ex,"Automatic project publication failed for {ProjectId}",id);}
                }
            }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
            catch(Exception ex){logger.LogError(ex,"Automatic project publication polling failed");}
            try{await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken);}
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested){break;}
        }
    }
}
