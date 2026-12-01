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
        (Guid Id, string Action)[] requests;
        await using(var scope=scopes.CreateAsyncScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<MoonDbContext>();
            var pending = await db.AuditEvents.AsNoTracking()
                .Where(a => (a.Action == ApprovedReportPublication.RequestedAction || a.Action == StoppagePublication.RequestedAction)
                    && !db.AuditEvents.Any(c => c.Action == (a.Action == StoppagePublication.RequestedAction
                        ? StoppagePublication.CompletedAction : ApprovedReportPublication.CompletedAction)
                        && c.SubjectType == a.SubjectType && c.SubjectId == a.SubjectId && c.ProjectId == a.ProjectId
                        && c.CorrelationId == a.CorrelationId))
                .OrderBy(a => a.OccurredAtUtc).ThenBy(a => a.Id).Select(a => new { a.Id, a.Action }).ToArrayAsync(ct);
            requests = pending.Select(a => (a.Id, a.Action)).ToArray();
        }
        foreach(var request in requests)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await using var scope=scopes.CreateAsyncScope();
                var result = request.Action == StoppagePublication.RequestedAction
                    ? await scope.ServiceProvider.GetRequiredService<StoppagePublication>().PublishAsync(request.Id, ct)
                    : await scope.ServiceProvider.GetRequiredService<ApprovedReportPublication>().PublishAsync(request.Id, ct);
                if(result.Code is not ("published" or "already_published"))
                    logger.LogWarning("Report publication blocked for intent {RequestId}: {Code}",request.Id,result.Code);
            }
            catch(OperationCanceledException) when(ct.IsCancellationRequested) { throw; }
            catch(Exception ex) { logger.LogError(ex,"Report publication failed for intent {RequestId}",request.Id); }
        }
    }
}

public static class ApprovedReportPublicEndpoints
{
    public static void MapApprovedReportPublicEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/approved-reports",ReadAsync).AllowAnonymous();
        endpoints.MapGet("/api/v1/public/reports/{code}",ReadLinkedAsync).AllowAnonymous();
        endpoints.MapGet("/api/v1/public/projects/{projectId:guid}/stoppage-notice", ReadStoppageAsync).AllowAnonymous();
    }

    public static async Task<IResult> ReadStoppageAsync(Guid projectId, HttpContext context, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        var service = context.RequestServices.GetService<StoppagePublication>();
        if (service is null) return Results.Json(new { code = "report_publication_unavailable" }, statusCode: 503);
        var report = await service.ReadPublicAsync(projectId, ct);
        return report is null ? Results.NotFound() : Results.Ok(report);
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
