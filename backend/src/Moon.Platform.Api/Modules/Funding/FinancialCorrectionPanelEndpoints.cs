using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record CorrectionPanelItem(Guid RequestAuditId,Guid ProjectId,string ProjectTitle,string Kind,Guid RecordId,
    string OriginalAmountRial,string CorrectedAmountRial,string Reason,string EvidenceRef,DateTimeOffset RequestedAtUtc,
    string Status,bool CanApprove);
public sealed record CorrectionPanelPage(IReadOnlyList<CorrectionPanelItem> Items,bool HasNextPage);
public sealed record SubmitPanelCorrection(Guid ProjectId,string Kind,Guid RecordId,string ExpectedAmountRial,
    string CorrectedAmountRial,string Reason,Guid EvidenceId,Guid CommandId);
public sealed record ConfirmPanelCorrection(Guid RequestAuditId,Guid CommandId);

public static class FinancialCorrectionPanelEndpoints
{
    private const int PageSize=25;
    public static void MapFinancialCorrectionPanelEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/v1/organization-panel/{organizationId:guid}/corrections",OrganizationAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/organization-panel/{organizationId:guid}/corrections",SubmitAsync).RequireAuthorization();
        endpoints.MapGet("/api/v1/admin-panel/projects/{projectId:guid}/corrections",MoonAsync).RequireAuthorization();
        endpoints.MapPost("/api/v1/admin-panel/projects/{projectId:guid}/corrections/approve",ConfirmAsync).RequireAuthorization();
    }

    internal static IDirectCorrectionAdmission? Admission(HttpContext context)
    {
        var providers=context.RequestServices?.GetServices<IDirectCorrectionAdmission>().Take(2).ToArray();
        return providers is {Length:1}?providers[0]:null;
    }

    public static async Task<IResult> OrganizationAsync(Guid organizationId,int? page,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!TryPage(page,out var offset))return Results.BadRequest(new{code="invalid_page"});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,PrincipalDesignationHistory.OrganizationScope(organizationId),
            organizationId,"finance.correction.request",ct)).Allowed)return Results.Forbid();
        return await ListAsync(db,organizationId,null,offset,false,caller,ct);
    }

    public static async Task<IResult> MoonAsync(Guid projectId,int? page,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(!TryPage(page,out var offset))return Results.BadRequest(new{code="invalid_page"});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,"finance.correction.approve",ct)).Allowed)
            return Results.Forbid();
        var receiving=await db.ProjectReceivingOrganizations.AsNoTracking().SingleOrDefaultAsync(x=>x.ProjectId==projectId,ct);
        if(receiving is null)return Results.NotFound();
        return await ListAsync(db,receiving.RegisteredOrganizationId,projectId,offset,Admission(context)is not null,caller,ct);
    }

    public static async Task<IResult> SubmitAsync(Guid organizationId,SubmitPanelCorrection input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,PrincipalDesignationHistory.OrganizationScope(organizationId),
                organizationId,"finance.correction.request",ct)).Allowed)return Results.Forbid();
        }
        var target=new CorrectionTarget(input.ProjectId,organizationId,input.Kind,input.RecordId);
        if(!DirectFinancialCorrection.Valid(target)||!Amount(input.ExpectedAmountRial,out var original)
            ||!Amount(input.CorrectedAmountRial,out var corrected)||original<=0||corrected==original
            ||input.EvidenceId==Guid.Empty||input.CommandId==Guid.Empty||string.IsNullOrWhiteSpace(input.Reason)||input.Reason.Length>4000)
            return Results.BadRequest(new{code="invalid_correction_request"});
        var admission=Admission(context);
        if(admission is null)return Unavailable();
        return Action(await new DirectFinancialCorrection(db,admission).RequestAsync(caller,
            new(target,original,corrected,input.Reason,input.EvidenceId,input.CommandId),ct));
    }

    public static async Task<IResult> ConfirmAsync(Guid projectId,ConfirmPanelCorrection input,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        CorrectionTarget target;
        await using(var tx=await db.Database.BeginTransactionAsync(ct))
        {
            if(!(await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,"finance.correction.approve",ct)).Allowed)
                return Results.Forbid();
            if(input.RequestAuditId==Guid.Empty||input.CommandId==Guid.Empty)return Results.BadRequest(new{code="invalid_correction_approval"});
            var row=await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x=>x.Id==input.RequestAuditId
                &&x.ProjectId==projectId.ToString("D")&&x.Action==DirectFinancialCorrection.RequestAction
                &&x.SubjectType=="direct_financial_correction",ct);
            var request=row is null?null:Parse<FinancialCorrectionRequestRecord>(row);
            if(row is null||request?.Baseline?.Target is not { } t||!DirectFinancialCorrection.Valid(t)
                ||t.ProjectId!=projectId||row.OrganizationId!=t.OrganizationId.ToString("D")
                ||row.SubjectId!=DirectFinancialCorrection.Scope(t))return Results.Conflict(new{code="correction_request_changed"});
            target=t;
        }
        var admission=Admission(context);
        if(admission is null)return Unavailable();
        // Domain command repeats scoped authorization and locks/re-attests the exact request.
        return Action(await new DirectFinancialCorrection(db,admission).ApproveAsync(caller,
            new(target,input.RequestAuditId,input.CommandId),ct));
    }

    private static async Task<IResult> ListAsync(MoonDbContext db,Guid organizationId,Guid? projectId,int offset,
        bool enabled,ClaimsPrincipal caller,CancellationToken ct)
    {
        var orgKey=organizationId.ToString("D");
        var projectKey=projectId?.ToString("D");
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.OrganizationId==orgKey
            &&(projectKey==null||x.ProjectId==projectKey)&&x.Action==DirectFinancialCorrection.RequestAction)
            .OrderByDescending(x=>x.OccurredAtUtc).ThenByDescending(x=>x.Id).Skip(offset).Take(PageSize+1).ToListAsync(ct);
        var result=new List<CorrectionPanelItem>();
        foreach(var row in rows.Take(PageSize))
        {
            var request=Parse<FinancialCorrectionRequestRecord>(row);
            if(request?.Baseline?.Target is not { } target||!DirectFinancialCorrection.Valid(target)
                ||target.OrganizationId!=organizationId||row.ProjectId!=target.ProjectId.ToString("D")
                ||row.SubjectType!="direct_financial_correction"||row.SubjectId!=DirectFinancialCorrection.Scope(target)
                ||!DirectFinancialCorrection.Evidence(row.ActorSubject)||!DirectFinancialCorrection.Evidence(request.EvidenceRef)
                ||request.EvidenceId==Guid.Empty||string.IsNullOrWhiteSpace(request.Reason)||request.Reason.Length>4000
                ||request.CorrectedAmountRial<0||request.CorrectedAmountRial==request.Baseline.OriginalAmountRial)
                return InvalidHistory();
            await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={target.ProjectId} FOR UPDATE",ct);
            var original=await DirectFinancialCorrection.ReadOriginalAsync(db,target,ct);
            if(original is null||original!=request.Baseline)return InvalidHistory();
            var history=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="direct_financial_correction"
                &&x.SubjectId==row.SubjectId&&(x.Action==DirectFinancialCorrection.RequestAction
                    ||x.Action==DirectFinancialCorrection.ApprovalAction)).Take(3).ToListAsync(ct);
            var requests=history.Where(x=>x.Action==DirectFinancialCorrection.RequestAction).ToArray();
            var approvals=history.Where(x=>x.Action==DirectFinancialCorrection.ApprovalAction).ToArray();
            if(requests.Length!=1||requests[0].Id!=row.Id||approvals.Length>1)return InvalidHistory();
            if(approvals.Length==1)
            {
                var a=approvals[0];var approved=Parse<FinancialCorrectionApprovalRecord>(a);
                if(approved is null||approved.RequestAuditId!=row.Id||approved.Request!=request
                    ||a.ProjectId!=row.ProjectId||a.OrganizationId!=row.OrganizationId||a.ActorSubject==row.ActorSubject
                    ||!DirectFinancialCorrection.Evidence(a.ActorSubject)||!DirectFinancialCorrection.Evidence(approved.EvidenceRef)
                    ||a.OccurredAtUtc<row.OccurredAtUtc)return InvalidHistory();
            }
            var title=await (from project in db.Projects.AsNoTracking()
                join version in db.ProjectVersions.AsNoTracking() on new{ProjectId=project.Id,Number=project.CurrentVersionNumber}
                    equals new{version.ProjectId,Number=version.VersionNumber}
                where project.Id==target.ProjectId select version.Title).SingleOrDefaultAsync(ct);
            if(title is null)return InvalidHistory();
            result.Add(new(row.Id,target.ProjectId,title,target.Kind,target.RecordId,
                original.OriginalAmountRial.ToString(CultureInfo.InvariantCulture),request.CorrectedAmountRial.ToString(CultureInfo.InvariantCulture),
                request.Reason,request.EvidenceRef,row.OccurredAtUtc,approvals.Length==1?"approved":"pending",
                enabled&&approvals.Length==0&&row.ActorSubject!=caller.FindFirstValue("sub")));
        }
        return Results.Ok(new CorrectionPanelPage(result,rows.Count>PageSize));
    }

    private static IResult InvalidHistory()=>Results.Conflict(new{code="correction_history_unverified"});
    private static IResult Unavailable()=>Results.Json(new{code="correction_evidence_unavailable"},statusCode:503);
    private static IResult Action(FinancialCorrectionResult r)=>r.Code switch
    {
        "requested" or "approved"=>Results.Ok(r),
        "invalid_correction_request" or "invalid_correction_approval"=>Results.BadRequest(r),
        "organization_correction_authority_required" or "moon_correction_authority_required"=>Results.Forbid(),
        _=>Results.Conflict(r)
    };
    private static bool Amount(string? s,out long amount)
    {
        amount=0;
        return s is {Length:>0 and <=19}&&s.All(c=>c is >= '0' and <= '9')
            &&long.TryParse(s,NumberStyles.None,CultureInfo.InvariantCulture,out amount);
    }
    private static bool TryPage(int? page,out int offset)
    {
        offset=0;var n=page??1;if(n<1||n>int.MaxValue/PageSize)return false;offset=(n-1)*PageSize;return true;
    }
    private static T? Parse<T>(AuditEvent row) where T:class
    {
        try{return JsonSerializer.Deserialize<T>(row.AfterJson??"null");}catch(JsonException){return null;}
    }
}
