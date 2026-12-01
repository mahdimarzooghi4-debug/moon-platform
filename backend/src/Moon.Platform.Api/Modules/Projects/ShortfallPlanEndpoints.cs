using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Projects;

public sealed record ShortfallSubmitInput(Guid ClosureAuditId,int ExpectedRevision,Guid CommandId,
    string Title,string Description,JsonElement ProposalData);
public sealed record ShortfallReviewInput(Guid ClosureAuditId,Guid VersionId,string PlanDigest,
    int ExpectedRevision,Guid CommandId,bool Approve,string? Reason);
public sealed record ShortfallPanelView(Guid ProjectId,Guid ClosureAuditId,int Revision,string Status,string BudgetRial,
    string Title,string Description,SubmittedPlanReview Plan,string? RejectionReason,bool CanSubmit,bool CanReview);

public static class ShortfallPlanEndpoints
{
    public static void MapShortfallPlanEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/startup-panel/projects/{projectId:guid}/shortfall-plan", ReadStartupAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/startup-panel/projects/{projectId:guid}/shortfall-plan", SubmitAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/creative-house/project-followup/{projectId:guid}/shortfall-plan", ReadAinehAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
        endpoints.MapPost("/api/v1/creative-house/project-followup/{projectId:guid}/shortfall-plan/review", ReviewAsync)
            .RequireAuthorization(AinehWorkspaceAdmission.Policy);
    }

    public static Task<IResult> ReadStartupAsync(Guid projectId,ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
        => ReadAsync(projectId,caller,context,db,true,ct);
    public static Task<IResult> ReadAinehAsync(Guid projectId,ClaimsPrincipal caller,HttpContext context,MoonDbContext db,CancellationToken ct)
        => ReadAsync(projectId,caller,context,db,false,ct);

    private static async Task<IResult> ReadAsync(Guid projectId,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,bool startup,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=new ScopedCapabilityService(db);
        if(startup ? !await auth.AuthorizeStartupReportAsync(caller,projectId,ct)
            : !await auth.AuthorizeAinehAsync(caller,"project.revise",ct))return Results.Forbid();
        if(!startup)await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE",ct);
        var closure=await DirectFundingClosure.ReadCurrentAsync(db,projectId,ct);
        if(closure.Code!="already_closed"||closure.AuditId is not Guid closureId
            ||closure.Closure is not {Outcome:DirectFundingClosure.Shortfall} record||record.ReceivedRial<=0)
            return Results.Conflict(new{code="shortfall_closure_required"});
        var state=await ShortfallRedesignCommands.ReadAsync(db,projectId,ct);
        if(state.Code!="ok")return Results.Conflict(new{code=state.Code});
        var versionId=state.Last?.VersionId??record.VersionId;
        var version=await db.ProjectVersions.AsNoTracking().SingleOrDefaultAsync(v=>v.ProjectId==projectId&&v.Id==versionId,ct);
        if(version is null||!version.IsLocked||version.LockedAtUtc is null)return Results.Conflict(new{code="redesign_baseline_changed"});
        var plan=CompleteProjectPlan.BuildReview(version);
        if(!plan.StructurallyComplete||plan.PlanDigest!=(state.Last?.PlanDigest??record.PlanDigest))
            return Results.Conflict(new{code="redesign_baseline_changed"});
        var key=projectId.ToString();
        var terminal=await db.AuditEvents.AsNoTracking().AnyAsync(a=>a.SubjectType=="project"&&a.SubjectId==key
            &&(a.Action=="execution.start.authorized"||a.Action=="execution.project.stopped"||a.Action=="execution.operational_closed"),ct)
            ||await db.Set<ExecutionStage>().AsNoTracking().AnyAsync(x=>x.ProjectId==projectId,ct);
        return Results.Ok(new ShortfallPanelView(projectId,closureId,state.Revision,state.Last?.Kind??"NOT_SUBMITTED",
            record.ReceivedRial.ToString(System.Globalization.CultureInfo.InvariantCulture),version.Title,version.Description??"",
            plan,state.Last?.Reason,startup&&!terminal&&(state.Last is null||state.Last.Kind==ShortfallRedesignCommands.Rejected),
            !startup&&!terminal&&state.Last?.Kind==ShortfallRedesignCommands.Submitted));
    }

    public static async Task<IResult> SubmitAsync(Guid projectId,ShortfallSubmitInput input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(input.ProposalData.ValueKind!=JsonValueKind.Object)return Results.BadRequest(new{code="invalid_redesign"});
        return Result(await new ShortfallRedesignCommands(db).SubmitAsync(caller,
            new(projectId,input.ClosureAuditId,input.ExpectedRevision,input.CommandId,input.Title,input.Description,input.ProposalData.GetRawText()),ct));
    }

    public static async Task<IResult> ReviewAsync(Guid projectId,ShortfallReviewInput input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        return Result(await new ShortfallRedesignCommands(db).ReviewAsync(caller,
            new(projectId,input.ClosureAuditId,input.VersionId,input.PlanDigest,input.ExpectedRevision,input.CommandId,input.Approve,input.Reason),ct));
    }

    private static IResult Result(ShortfallPlanState state)=>state.Code switch
    {
        "applied"=>Results.Ok(new{state.Code,state.Revision}),
        "startup_authority_required" or "aineh_authority_required"=>Results.Forbid(),
        "invalid_redesign" or "invalid_redesign_review"=>Results.BadRequest(new{state.Code}),
        _=>Results.Conflict(new{state.Code})
    };
}
