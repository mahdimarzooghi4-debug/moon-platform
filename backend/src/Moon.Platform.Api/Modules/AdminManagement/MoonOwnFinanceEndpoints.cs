using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.AdminManagement;

// Documentary submissions, not recognized revenue, verified bank transactions,
// ledger postings or available balance. The evidence reference is supplied by the
// authorized recorder and is not an attestation by the software.
public sealed record OwnFinanceSubmission(Guid CommandId,string Category,string Amount,string Currency,
    string OccurredOn,string SourceRef,string TransactionRef,string EvidenceRef,string? Description,Guid? ProjectId);
public sealed record OwnFinanceEntry(Guid Id,OwnFinanceSubmission Submission,DateTimeOffset RecordedAtUtc,string Status);
public sealed record OwnFinancePage(IReadOnlyList<OwnFinanceEntry> Items,bool HasNextPage,bool CanRecord);
public static class MoonOwnFinanceEndpoints
{
    internal const string SubjectType="moon_own_finance_submission";
    private const string ReadOperation="finance.own.read";
    private const string RecordOperation="finance.own.record";
    private const string Status="submitted_unverified";
    public static void MapMoonOwnFinanceEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/v1/admin-panel/own-finance/{domain}/{id:guid}",ReadEntryAsync).RequireAuthorization();
        app.MapGet("/api/v1/admin-panel/own-finance/{domain}",ReadAsync).RequireAuthorization();
        app.MapPost("/api/v1/admin-panel/own-finance/{domain}",RecordAsync).RequireAuthorization();
    }
    private static MoonOwnFinanceDomain Domain(string domain)=>domain switch
    {
        "revenues"=>MoonOwnFinanceDomain.MoonRevenue,"fund"=>MoonOwnFinanceDomain.FundHistory,
        _=>MoonOwnFinanceDomain.Unknown
    };
    private static string Action(string domain)=>"moon.own_finance."+domain+".submitted";
    private static bool Text(string? value,int max)=>!string.IsNullOrWhiteSpace(value)&&value.Length<=max
        && value==value.Trim()&&!value.Any(char.IsControl);
    public static bool Valid(string domain,OwnFinanceSubmission s)
    {
        var kind=Domain(domain);
        return kind!=MoonOwnFinanceDomain.Unknown&&MoonOwnFinanceBoundary.Classify(s.Category)==kind
            &&s.CommandId!=Guid.Empty&&Text(s.Amount,64)&&Regex.IsMatch(s.Amount,@"\A[0-9]+(?:\.[0-9]+)?\z")
            &&s.Amount.Any(c=>c is >= '1' and <= '9')
            &&Text(s.Currency,3)&&Regex.IsMatch(s.Currency,@"\A[A-Z]{3}\z")
            &&Text(s.OccurredOn,10)&&DateOnly.TryParseExact(s.OccurredOn,"yyyy-MM-dd",CultureInfo.InvariantCulture,DateTimeStyles.None,out _)
            &&Text(s.SourceRef,200)&&Text(s.TransactionRef,200)&&Text(s.EvidenceRef,200)
            &&(s.Description is null||Text(s.Description,2000))
            &&s.ProjectId!=Guid.Empty&&(s.Category!="MOON_REVENUE_STARTUP"||s.ProjectId is not null);
    }
    private static string Fingerprint(OwnFinanceSubmission s)=>Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(JsonSerializer.Serialize(new[]{s.SourceRef,s.TransactionRef}))));
    private static OwnFinanceEntry? Parse(AuditEvent row,string domain)
    {
        try
        {
            var s=JsonSerializer.Deserialize<OwnFinanceSubmission>(row.AfterJson??"null");
            if(s is null||!Valid(domain,s)||row.SubjectType!=SubjectType||row.Action!=Action(domain)
                ||row.SubjectId!=Fingerprint(s)||row.CorrelationId!=s.CommandId.ToString("D")
                ||row.ProjectId!=s.ProjectId?.ToString("D")||string.IsNullOrWhiteSpace(row.ActorSubject))return null;
            return new(row.Id,s,row.OccurredAtUtc,Status);
        }
        catch(JsonException){return null;}
    }
    private static async Task<IResult> ReadEntryAsync(string domain, Guid id, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (Domain(domain) == MoonOwnFinanceDomain.Unknown) return Results.NotFound();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await new ScopedCapabilityService(db).AuthorizeAsync(caller, "moon", null, ReadOperation, ct)).Allowed)
            return Results.Forbid();
        var row = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == id && x.Action == Action(domain), ct);
        if (row is null) return Results.NotFound();
        var entry = Parse(row, domain);
        return entry is null ? Results.Conflict(new { code = "own_finance_history_invalid" }) : Results.Ok(entry);
    }

    public static async Task<IResult> ReadAsync(string domain,int? page,ClaimsPrincipal caller,HttpContext context,
        MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(Domain(domain)==MoonOwnFinanceDomain.Unknown)return Results.NotFound();
        if(page is <1 or >100000)return Results.BadRequest(new{code="invalid_page"});
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=new ScopedCapabilityService(db);
        if(!(await auth.AuthorizeAsync(caller,"moon",null,ReadOperation,ct)).Allowed)return Results.Forbid();
        var canRecord=(await auth.AuthorizeAsync(caller,"moon",null,RecordOperation,ct)).Allowed;
        var rows=await db.AuditEvents.AsNoTracking().Where(x=>x.Action==Action(domain))
            .OrderByDescending(x=>x.OccurredAtUtc).ThenByDescending(x=>x.Id).Skip(((page??1)-1)*50).Take(51).ToListAsync(ct);
        var items=rows.Select(x=>Parse(x,domain)).ToArray();
        if(items.Any(x=>x is null))return Results.Conflict(new{code="own_finance_history_invalid"});
        return Results.Ok(new OwnFinancePage(items.Take(50).Select(x=>x!).ToArray(),rows.Count>50,canRecord));
    }
    public static async Task<IResult> RecordAsync(string domain,OwnFinanceSubmission submission,ClaimsPrincipal caller,
        HttpContext context,MoonDbContext db,CancellationToken ct)
    {
        context.Response.Headers.CacheControl="no-store";
        if(Domain(domain)==MoonOwnFinanceDomain.Unknown)return Results.NotFound();
        await using var tx=await db.Database.BeginTransactionAsync(ct);
        var auth=new ScopedCapabilityService(db);
        if(!(await auth.AuthorizeAsync(caller,"moon",null,RecordOperation,ct)).Allowed)return Results.Forbid();
        if(!Valid(domain,submission))return Results.BadRequest(new{code="invalid_own_finance_submission"});
        if(submission.ProjectId is Guid id&&!await db.Projects.AsNoTracking().AnyAsync(x=>x.Id==id,ct))
            return Results.BadRequest(new{code="project_reference_unknown"});
        // Scope authorization holds the global Moon principal transaction lock,
        // serializing submissions even across domains and replicas.
        var subject=caller.FindFirstValue("sub")!;
        var correlation=submission.CommandId.ToString("D");
        var fingerprint=Fingerprint(submission);
        var prior=await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType==SubjectType&&x.CorrelationId==correlation)
            .Take(2).ToListAsync(ct);
        if(prior.Count>0)
        {
            var row=prior.Count==1?prior[0]:null;
            var entry=row is null?null:Parse(row,domain);
            return entry is not null&&entry.Submission==submission&&row!.ActorSubject==subject
                ?Results.Ok(entry):Results.Conflict(new{code="command_conflict"});
        }
        if(await db.AuditEvents.AsNoTracking().AnyAsync(x=>x.SubjectType==SubjectType&&x.SubjectId==fingerprint,ct))
            return Results.Conflict(new{code="document_transaction_already_submitted"});
        var auditId=await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject,Action(domain),SubjectType,
            fingerprint,correlation,ProjectId:submission.ProjectId?.ToString("D"),AfterJson:JsonSerializer.Serialize(submission)),ct);
        var persisted=await db.AuditEvents.AsNoTracking().SingleAsync(x=>x.Id==auditId,ct);
        var result=Parse(persisted,domain);
        if(result is null)return Results.Conflict(new{code="own_finance_history_invalid"});
        await tx.CommitAsync(ct);
        return Results.Ok(result);
    }
}
