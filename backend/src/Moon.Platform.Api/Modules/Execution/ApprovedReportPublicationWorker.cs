using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;

namespace Moon.Platform.Api.Modules.Execution;

// Development-only worker, enabled explicitly with Reports:AutomaticPublicationEnabled.
// Failed requests remain durable and retryable; no SMS or settlement is implied.
public sealed class ApprovedReportPublicationWorker(IServiceScopeFactory scopes,
    ILogger<ApprovedReportPublicationWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            try { await DispatchPendingAsync(stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch(Exception ex) { logger.LogError(ex,"Report publication polling failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(5),stoppingToken); }
            catch(OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
        }
    }

    public async Task DispatchPendingAsync(CancellationToken ct)
    {
        Guid[] requests;
        await using(var scope=scopes.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
            requests=await db.AuditEvents.AsNoTracking().Where(a=>a.Action==ApprovedReportPublication.RequestedAction
                && !db.AuditEvents.Any(c=>c.Action==ApprovedReportPublication.CompletedAction
                    && c.SubjectType==a.SubjectType&&c.SubjectId==a.SubjectId&&c.ProjectId==a.ProjectId
                    && c.CorrelationId==a.CorrelationId))
                .OrderBy(a=>a.OccurredAtUtc).ThenBy(a=>a.Id).Select(a=>a.Id).ToArrayAsync(ct);
        }
        foreach(var request in requests)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var result=await scope.ServiceProvider.GetRequiredService<ApprovedReportPublication>().PublishAsync(request,ct);
                if(result.Code is not ("published" or "already_published"))
                    logger.LogWarning("Report publication blocked for intent {RequestId}: {Code}",request,result.Code);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
            catch(Exception ex) { logger.LogError(ex,"Report publication failed for intent {RequestId}",request); }
        }
    }
}

public static class ApprovedReportPublicEndpoints
{
    public static void MapApprovedReportPublicEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/approved-reports",ReadAsync).AllowAnonymous();
        endpoints.MapGet("/api/v1/public/reports/{code}",ReadLinkedAsync).AllowAnonymous();
    }

    public static async Task<IResult> ReadLinkedAsync(string code,HttpContext context,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        if(code.Length!=32||!Guid.TryParseExact(code,"N",out var id)||id==Guid.Empty)return Results.NotFound();
        var services=context.RequestServices.GetServices<ApprovedReportPublication>().Take(2).ToArray();
        if(services.Length!=1)return Results.Json(new {code="report_publication_unavailable"},statusCode:503);
        try
        {
            var report=await services[0].ReadLinkedReportAsync(id,ct);
            return report is null?Results.NotFound():Results.Ok(report);
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException or OverflowException
            or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            return Results.Json(new {code="report_publication_unavailable"},statusCode:503);
        }
    }

    public static async Task<IResult> ReadAsync(Guid projectId,HttpContext context,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        context.Response.Headers["X-Content-Type-Options"]="nosniff";
        var services=context.RequestServices.GetServices<ApprovedReportPublication>().Take(2).ToArray();
        if(services.Length!=1)return Results.Json(new {code="report_publication_unavailable"},statusCode:503);
        try
        {
            var reports=await services[0].ReadPublicAsync(projectId,ct);
            return reports is null?Results.NotFound():Results.Ok(reports);
        }
        catch(Exception ex) when(ex is System.Text.Json.JsonException or InvalidOperationException or OverflowException
            or IOException or UnauthorizedAccessException or InvalidDataException or System.Text.DecoderFallbackException)
        {
            return Results.Json(new {code="report_publication_unavailable"},statusCode:503);
        }
    }
}
