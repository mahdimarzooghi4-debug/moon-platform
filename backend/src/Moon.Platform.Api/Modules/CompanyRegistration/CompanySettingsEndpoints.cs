using System.Data;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.CompanyRegistration;

public static class CompanySettingsEndpoints
{
    public static void MapCompanySettingsEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/v1/company-panel/settings").RequireAuthorization();
        group.MapGet("", ReadAsync);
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
        return Results.Ok(new { profile = profile[0] });
    }
}
