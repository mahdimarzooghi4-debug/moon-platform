using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.StartupRegistration;

namespace Moon.Platform.Api.Modules.CompanyRegistration;

public static class CompanySettingsEndpoints
{
    public static void MapCompanySettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/company-panel/settings").RequireAuthorization();
        group.MapGet("", ReadAsync);
        group.MapPost("/representative-change", RequestAsync);
        var admin = endpoints.MapGroup("/api/v1/admin/company-representative-changes").RequireAuthorization();
        admin.MapGet("", ReviewListAsync);
        admin.MapGet("/{id:guid}/letter", ReviewLetterAsync);
    }

    public static async Task<IResult> ReadAsync(ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) is not Guid companyId)
            return Results.Forbid();
        var subject = caller.FindFirstValue("sub");
        var profile = await db.CompanyApplications.AsNoTracking().Where(x => x.ActivatedOrganizationId == companyId
            && x.Status == "approved" && x.ActivationSubject == subject)
            .Select(x => new { x.Name, x.NationalIdentifier, x.RegistrationNumber, x.LegalForm, x.RegistrationDate,
                x.ActivityField, x.Province, x.City, x.Address, x.Email, x.Telephone, x.RepresentativeFirstName,
                x.RepresentativeLastName, x.RepresentativeNationalId, x.RepresentativePosition, x.Mobile,
                x.TaxFileStatus, x.EconomicCode, x.TaxIdentifier, x.SubmittedAtUtc,
                HasRepresentativeLetter = x.RepresentativeLetter.Length > 0,
                HasEstablishmentNotice = x.EstablishmentNotice.Length > 0,
                HasArticles = x.ArticlesOfAssociation.Length > 0,
                HasLatestChanges = x.LatestChangesNotice.Length > 0 }).Take(2).ToListAsync(ct);
        if (profile.Count != 1) return Results.Conflict(new { code = "company_profile_unavailable" });
        var requests = await db.Set<CompanyRepresentativeChange>().AsNoTracking()
            .Where(x => x.CompanyId == companyId).OrderByDescending(x => x.RequestedAtUtc).Take(20)
            .Select(x => new { x.FirstName, x.LastName, x.RequestedAtUtc, Status = "submitted" }).ToListAsync(ct);
        return Results.Ok(new { profile = profile[0], requests });
    }

    public static async Task<IResult> RequestAsync(ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (!http.Request.HasFormContentType || http.Request.ContentLength > 10L * 1024 * 1024 + 65536)
            return Results.BadRequest(new { code = "invalid_representative_request" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) is not Guid companyId)
            return Results.Forbid();
        var subject = caller.FindFirstValue("sub")!;
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.organizations WHERE \"Id\"={companyId} FOR UPDATE", ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) != companyId)
            return Results.Forbid();
        if (await db.CompanyApplications.AsNoTracking().CountAsync(x => x.ActivatedOrganizationId == companyId
            && x.Status == "approved" && x.ActivationSubject == subject, ct) != 1)
            return Results.Conflict(new { code = "company_profile_unavailable" });
        var form = await http.Request.ReadFormAsync(ct);
        string Field(string name) => form[name].ToString().Trim();
        var first = Field("firstName"); var last = Field("lastName"); var nationalId = Field("nationalId");
        var mobile = Field("mobile"); var position = Field("position"); var reason = Field("reason");
        var letter = form.Files.GetFile("letter");
        if (!Guid.TryParse(Field("requestId"), out var id) || id == Guid.Empty
            || first.Length is < 1 or > 100 || last.Length is < 1 or > 100 || first.Length + last.Length + 1 > 200
            || !CompanyRegistrationValidation.IsDigits(nationalId, 10) || !StartupMobileVerification.IsMobile(mobile)
            || position.Length is < 1 or > 120 || reason.Length is < 1 or > 2000
            || form.Files.Count != 1 || letter is null || letter.Length is < 1 or > 10485760)
            return Results.BadRequest(new { code = "invalid_representative_request" });
        using var buffer = new MemoryStream((int)letter.Length);
        await letter.CopyToAsync(buffer, ct);
        var bytes = buffer.ToArray();
        if (!CompanyRegistrationValidation.IsSupportedDocument(bytes))
            return Results.BadRequest(new { code = "invalid_representative_document" });
        var previous = await db.Set<CompanyRepresentativeChange>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (previous is not null)
        {
            if (previous.CompanyId != companyId || previous.RequestedBySubject != subject
                || previous.FirstName != first || previous.LastName != last || previous.NationalId != nationalId
                || previous.Mobile != mobile || previous.Position != position || previous.Reason != reason
                || !previous.RepresentativeLetter.AsSpan().SequenceEqual(bytes))
                return Results.Conflict(new { code = "representative_request_conflict" });
            return Results.Ok(new { status = "submitted" });
        }
        // Until review/transfer contracts exist, one open intake per company.
        if (await db.Set<CompanyRepresentativeChange>().AnyAsync(x => x.CompanyId == companyId, ct))
            return Results.Conflict(new { code = "representative_request_pending" });
        db.Set<CompanyRepresentativeChange>().Add(new CompanyRepresentativeChange { Id = id, CompanyId = companyId,
            RequestedBySubject = subject, FirstName = first, LastName = last, NationalId = nationalId,
            Mobile = mobile, Position = position, Reason = reason, RepresentativeLetter = bytes });
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(subject, "company.representative_change.submitted",
            "company_representative_change", id.ToString("D"), id.ToString("D"), OrganizationId: companyId.ToString("D")), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { status = "submitted" });
    }

    public static async Task<IResult> ReviewListAsync(int? page, ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (page is < 1 or > 100000) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await new AccountApprovalAdmission(db).AuthorizeAsync(caller, AccountApprovalTarget.CompanyRepresentative, null, ct)).Allowed)
            return Results.Forbid();
        var rows = await (from r in db.Set<CompanyRepresentativeChange>().AsNoTracking()
            join o in db.Organizations.AsNoTracking() on r.CompanyId equals o.Id
            orderby r.RequestedAtUtc descending, r.Id
            select new { r.Id, CompanyName = o.Name, r.FirstName, r.LastName, r.NationalId, r.Mobile, r.Position,
                r.Reason, r.RequestedAtUtc, Status = "submitted" }).Skip(((page ?? 1) - 1) * 25).Take(26).ToListAsync(ct);
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, "company.representative_change.list_read",
            "company_representative_change", "list", http.TraceIdentifier), ct);
        await tx.CommitAsync(ct);
        return Results.Ok(new { items = rows.Take(25), hasNextPage = rows.Count > 25 });
    }

    public static async Task<IResult> ReviewLetterAsync(Guid id, ClaimsPrincipal caller, HttpContext http, MoonDbContext db, CancellationToken ct)
    {
        http.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!(await new AccountApprovalAdmission(db).AuthorizeAsync(caller, AccountApprovalTarget.CompanyRepresentative, null, ct)).Allowed)
            return Results.Forbid();
        var row = await db.Set<CompanyRepresentativeChange>().AsNoTracking().SingleOrDefaultAsync(x => x.Id == id, ct);
        if (row is null) return Results.NotFound();
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, "company.representative_change.letter_read",
            "company_representative_change", id.ToString("D"), http.TraceIdentifier, OrganizationId: row.CompanyId.ToString("D")), ct);
        await tx.CommitAsync(ct);
        return Results.File(row.RepresentativeLetter, "application/octet-stream", "representative-letter");
    }
}
