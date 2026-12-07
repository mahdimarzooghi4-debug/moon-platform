using System.Data;
using System.Globalization;
using System.Security.Claims;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record RequestTaxCertificate(Guid ReceiptId);
public sealed record IssueTaxCertificate(string? LetterNumber = null);
public sealed record TaxCertificateView(Guid ReceiptId, string CompanyName, string NationalIdentifier,
    string OrganizationName, string ProjectTitle, string AmountRial, DateTimeOffset RequestedAtUtc,
    string? LetterNumber = null, DateTimeOffset? IssuedAtUtc = null, bool ReceiptUnderCorrection = false,
    TaxCertificateDocument? Document = null);
public sealed record TaxCertificateDocument(string TaxOffice, string TaxOfficeCode, DateTimeOffset ReceivedAtUtc,
    string SignerName, string SignerTitle, Guid SignatureRevision, string SignatureDigest, string SignaturePngBase64, string TemplateVersion);

public static class TaxCertificateEndpoints
{
    private const string SubjectType = "tax_certificate_172";
    private const string Requested = "tax_certificate.requested";
    private const string Issued = "tax_certificate.issued";
    private sealed record RequestSnapshot(Guid CompanyId, Guid ReceiptId, string CompanyName,
        string NationalIdentifier, string OrganizationName, string ProjectTitle, long AmountRial);
    private sealed record IssuedLetter(Guid RequestId, string LetterNumber, string? NumberingAuthorizationReference = null,
        Guid? SignatureRevision = null, string? SignerName = null, string? SignerTitle = null, string? SignatureDigest = null,
        string? TaxOffice = null, string? TaxOfficeCode = null, DateTimeOffset? ReceivedAtUtc = null, string? TemplateVersion = null);

    public static void MapTaxCertificateEndpoints(this IEndpointRouteBuilder endpoints)
    {
        const string company = "/api/v1/company-panel/certificates";
        const string organization = "/api/v1/organization-panel/{organizationId:guid}/workspace/certificates";
        endpoints.MapGet(company, ListCompanyAsync).RequireAuthorization();
        endpoints.MapPost(company, RequestAsync).RequireAuthorization();
        endpoints.MapGet(company + "/{receiptId:guid}", DetailCompanyAsync).RequireAuthorization();
        endpoints.MapGet(organization, ListOrganizationAsync).RequireAuthorization();
        endpoints.MapPost(organization + "/{receiptId:guid}/issue", IssueAsync).RequireAuthorization();
    }

    public static async Task<IResult> ListCompanyAsync(ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) is not Guid companyId)
            return Results.Forbid();
        var ids = await db.DirectFundingReceipts.AsNoTracking().Where(x =>
            x.ContributorRef == companyId && x.ContributorKind == "COMPANY").Select(x => x.Id.ToString()).ToArrayAsync(ct);
        var events = await db.AuditEvents.AsNoTracking().Where(x =>
            x.SubjectType == SubjectType && ids.Contains(x.SubjectId)).ToListAsync(ct);
        return Results.Ok(await ViewsAsync(db, events, companyId, ct));
    }

    // Only the owning company can retrieve a complete issued letter. No image-only endpoint.
    public static async Task<IResult> DetailCompanyAsync(Guid receiptId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) is not Guid companyId)
            return Results.Forbid();
        var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == receiptId && x.ContributorRef == companyId && x.ContributorKind == "COMPANY", ct);
        if (receipt is null) return Results.NotFound();
        var key = receiptId.ToString("D");
        var events = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == SubjectType && x.SubjectId == key).ToListAsync(ct);
        var view = (await ViewsAsync(db, events, companyId, ct)).SingleOrDefault();
        if (view is null) return Results.NotFound();
        if (view.ReceiptUnderCorrection || view.IssuedAtUtc is null) return Results.Ok(view);
        var issuedRow = events.Single(x => x.Action == Issued);
        var letter = ReadIssued(issuedRow);
        // Historical documents are not retrospectively signed or furnished with guessed tax offices.
        if (letter.TemplateVersion is null) return Results.Ok(view);
        if (letter.TemplateVersion != "emdad-a4-v1" || letter.SignatureRevision is not Guid revision
            || letter.ReceivedAtUtc is not DateTimeOffset received || received != receipt.ReceivedAtUtc
            || string.IsNullOrWhiteSpace(letter.TaxOffice) || string.IsNullOrWhiteSpace(letter.TaxOfficeCode)
            || string.IsNullOrWhiteSpace(letter.SignerName) || string.IsNullOrWhiteSpace(letter.SignerTitle)
            || string.IsNullOrWhiteSpace(letter.SignatureDigest))
            return Results.Conflict(new { code = "certificate_document_unverified" });
        var bytes = await TaxCertificateIssuerSettings.ReadApprovedSignatureAsync(db, receipt.OrganizationId, revision,
            letter.SignerName, letter.SignerTitle, letter.SignatureDigest, ct);
        if (bytes is null) return Results.Conflict(new { code = "certificate_document_unverified" });
        return Results.Ok(view with { Document = new(letter.TaxOffice, letter.TaxOfficeCode, received,
            letter.SignerName, letter.SignerTitle, revision, letter.SignatureDigest, Convert.ToBase64String(bytes), letter.TemplateVersion) });
    }

    private static async Task<IResult> ListOrganizationAsync(Guid organizationId, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, ct);
        if (!(await OrganizationPanelEndpoints.GetContextsAsync(caller, db, ct)).Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();
        var key = organizationId.ToString("D");
        var events = await db.AuditEvents.AsNoTracking().Where(x =>
            x.SubjectType == SubjectType && x.OrganizationId == key).ToListAsync(ct);
        return Results.Ok(new { items = await ViewsAsync(db, events, null, ct),
            canIssue = await TaxCertificateIssuerSettings.AllowedAsync(db,configuration,organizationId,caller,ct),
            signatureApproved = await TaxCertificateIssuerSettings.ActiveSignatureAsync(db, organizationId, configuration, ct) is not null,
            automaticNumbering = configuration.GetValue<bool>("TaxCertificates:AutomaticLetterNumberingEnabled"),
            automaticNumberingReady = TaxCertificateNumbering.FromConfiguration(configuration, organizationId) is not null });
    }

    public static async Task<IResult> RequestAsync(RequestTaxCertificate input, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (input.ReceiptId == Guid.Empty) return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (await CompanyReceiptEndpoints.ResolveCompanyAsync(db, caller, ct) is not Guid companyId)
            return Results.Forbid();
        var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == input.ReceiptId && x.ContributorKind == "COMPANY" && x.ContributorRef == companyId, ct);
        if (receipt is null) return Results.NotFound();
        var receiptKey = receipt.Id.ToString("D");
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={receipt.ProjectId} FOR UPDATE", ct);
        var events = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == SubjectType
            && x.SubjectId == receiptKey).ToListAsync(ct);
        if (events.Any(x => x.Action == Requested)) return Results.Ok();

        if (!await db.ProjectReceivingOrganizations.AsNoTracking().AnyAsync(x =>
            x.ProjectId == receipt.ProjectId && x.AssociationId == receipt.AssociationId
            && x.RegisteredOrganizationId == receipt.OrganizationId, ct))
            return Results.Conflict(new { code = "receipt_assignment_unavailable" });
        var attribution = await db.AuditEvents.AsNoTracking().Where(x =>
            x.SubjectType == "direct_receipt" && x.SubjectId == receiptKey && x.Action == CompanyReceiptEndpoints.AttributionAction
            && x.OrganizationId == companyId.ToString() && x.ProjectId == receipt.ProjectId.ToString()
            && x.ActorSubject == receipt.ActorSubject && x.CorrelationId == receipt.CommandId.ToString()).Take(2).ToListAsync(ct);
        var binding = new CompanyReceiptAttribution(receipt.Id, companyId, receipt.ProjectId, receipt.AssociationId);
        if (attribution.Count != 1 || !CompanyReceiptEndpoints.MatchesAttribution(attribution[0].AfterJson, binding))
            return Results.NotFound();
        if (!await TaxCertificateIssuerSettings.IsEmdadAsync(db,configuration,receipt.OrganizationId,ct))
            return Results.Conflict(new { code = "certificate_issuer_unavailable" });
        if (await HasCorrectionAsync(db, receiptKey, ct))
            return Results.Conflict(new { code = "certificate_receipt_under_correction" });
        var company = await db.CompanyApplications.AsNoTracking().Where(x => x.ActivatedOrganizationId == companyId && x.Status == "approved")
            .Select(x => new { x.Name, x.NationalIdentifier }).SingleOrDefaultAsync(ct);
        var project = await db.ProjectVersions.AsNoTracking().Where(x =>
            x.Id == receipt.ProjectVersionId && x.ProjectId == receipt.ProjectId).Select(x => x.Title).SingleOrDefaultAsync(ct);
        var organization = await db.Organizations.AsNoTracking().Where(x => x.Id == receipt.OrganizationId && x.Status == "active")
            .Select(x => x.Name).SingleOrDefaultAsync(ct);
        if (company is null || company.NationalIdentifier.Length != 11
            || company.NationalIdentifier.Any(c => !char.IsAsciiDigit(c))
            || project is null || organization is null || receipt.AmountRial <= 0)
            return Results.Conflict(new { code = "certificate_receipt_incomplete" });

        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, Requested,
            SubjectType, receiptKey, Guid.NewGuid().ToString("D"), OrganizationId: receipt.OrganizationId.ToString("D"),
            ProjectId: receipt.ProjectId.ToString("D"), AfterJson: JsonSerializer.Serialize(
                new RequestSnapshot(companyId, receipt.Id, company.Name, company.NationalIdentifier, organization, project, receipt.AmountRial))), ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    public static async Task<IResult> IssueAsync(Guid organizationId, Guid receiptId, IssueTaxCertificate input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var automatic = configuration.GetValue<bool>("TaxCertificates:AutomaticLetterNumberingEnabled");
        var letter = input.LetterNumber?.Trim();
        if (automatic && input.LetterNumber is not null)
            return Results.BadRequest(new { code = "automatic_letter_number_required" });
        if (!automatic && (letter is not { Length: > 0 and <= 100 } || !letter.Any(char.IsLetterOrDigit) || letter.Any(char.IsControl)))
            return Results.BadRequest(new { code = "invalid_official_letter_number" });
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await TaxCertificateIssuerSettings.LockAsync(db,organizationId,ct);
        if (!await TaxCertificateIssuerSettings.AllowedAsync(db,configuration,organizationId,caller,ct)
            || !(await OrganizationPanelEndpoints.GetContextsAsync(caller, db, ct)).Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();
        var key = organizationId.ToString("D");
        var receiptKey = receiptId.ToString("D");
        var receipt = await db.DirectFundingReceipts.AsNoTracking().SingleOrDefaultAsync(x =>
            x.Id == receiptId && x.OrganizationId == organizationId, ct);
        if (receipt is null) return Results.NotFound();
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT 1 FROM moon.projects WHERE \"Id\"={receipt.ProjectId} FOR UPDATE", ct);
        var rows = await db.AuditEvents.AsNoTracking().Where(x =>
            x.SubjectType == SubjectType && x.OrganizationId == key
            && (x.Action == Issued || x.Action == Requested && x.SubjectId == receiptKey)).ToListAsync(ct);
        var request = rows.SingleOrDefault(x => x.Action == Requested);
        if (request is null) return Results.NotFound();
        var prior = rows.SingleOrDefault(x => x.Action == Issued && x.SubjectId == receiptKey);
        if (prior is not null)
            return automatic || ReadIssued(prior).LetterNumber == letter ? Results.Ok() : Results.Conflict(new { code = "certificate_already_issued" });
        if (await HasCorrectionAsync(db, receiptKey, ct))
            return Results.Conflict(new { code = "certificate_receipt_under_correction" });
        var signature = await TaxCertificateIssuerSettings.ActiveSignatureAsync(db, organizationId, configuration, ct);
        if (signature is null) return Results.Conflict(new { code = "certificate_signature_not_approved" });
        var requested = JsonSerializer.Deserialize<RequestSnapshot>(request.AfterJson ?? "null");
        if (requested is null || requested.ReceiptId != receiptId || receipt.ContributorKind != "COMPANY"
            || requested.CompanyId != receipt.ContributorRef || requested.AmountRial != receipt.AmountRial)
            return Results.Conflict(new { code = "certificate_document_unverified" });
        var tax = await db.CompanyApplications.AsNoTracking().Where(x => x.ActivatedOrganizationId == requested.CompanyId
            && x.Status == "approved").Select(x => new { x.TaxOffice, x.TaxOfficeCode }).SingleOrDefaultAsync(ct);
        if (tax is null || string.IsNullOrWhiteSpace(tax.TaxOffice) || string.IsNullOrWhiteSpace(tax.TaxOfficeCode))
            return Results.Conflict(new { code = "certificate_tax_office_missing" });
        var existingNumbers = rows.Where(x => x.Action == Issued).Select(x => NormalizeNumber(ReadIssued(x).LetterNumber)).ToArray();
        string? numberingAuthorization = null;
        if (automatic)
        {
            var policy = TaxCertificateNumbering.FromConfiguration(configuration, organizationId);
            if (policy is null)
                return Results.Conflict(new { code = "certificate_numbering_unavailable" });
            // The organization advisory transaction lock serializes all issuance and numbering.
            letter = TaxCertificateNumbering.Next(policy, existingNumbers);
            if (letter is null)
                return Results.Conflict(new { code = "certificate_numbering_unavailable" });
            numberingAuthorization = policy.AuthorizationReference;
        }
        if (letter is null || existingNumbers.Contains(NormalizeNumber(letter)))
            return Results.Conflict(new { code = "certificate_letter_in_use" });

        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, Issued, SubjectType,
            receiptKey, Guid.NewGuid().ToString("D"), OrganizationId: key, ProjectId: request.ProjectId,
            AfterJson: JsonSerializer.Serialize(new IssuedLetter(request.Id, letter, numberingAuthorization, signature.RevisionId,
                signature.Name, signature.Title, signature.Digest, tax.TaxOffice.Trim(), tax.TaxOfficeCode.Trim(),
                receipt.ReceivedAtUtc, "emdad-a4-v1"))), ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    private static string NormalizeNumber(string number) => string.Concat(number.Normalize(NormalizationForm.FormKC)
        .Where(c => !char.IsWhiteSpace(c)).Select(c => CharUnicodeInfo.GetDecimalDigitValue(c) >= 0
            ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)) : char.ToUpperInvariant(c)));

    private static IssuedLetter ReadIssued(AuditEvent row) => JsonSerializer.Deserialize<IssuedLetter>(row.AfterJson ?? "")
        ?? throw new InvalidOperationException("Certificate issuance lineage is missing.");

    private static Task<bool> HasCorrectionAsync(MoonDbContext db, string receiptKey, CancellationToken ct) =>
        db.AuditEvents.AsNoTracking().AnyAsync(x => x.SubjectType == "direct_financial_correction"
            && x.SubjectId == DirectFinancialCorrection.Receipt + ":" + receiptKey
            && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction), ct);

    private static async Task<IReadOnlyList<TaxCertificateView>> ViewsAsync(MoonDbContext db, IReadOnlyList<AuditEvent> events,
        Guid? company, CancellationToken ct)
    {
        var requests = events.Where(x => x.Action == Requested).OrderByDescending(x => x.OccurredAtUtc).ToArray();
        var correctionKeys = requests.Select(x => DirectFinancialCorrection.Receipt + ":" + x.SubjectId).ToArray();
        var corrected = await db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == "direct_financial_correction"
            && correctionKeys.Contains(x.SubjectId)
            && (x.Action == DirectFinancialCorrection.RequestAction || x.Action == DirectFinancialCorrection.ApprovalAction))
            .Select(x => x.SubjectId).ToHashSetAsync(ct);
        var issued = events.Where(x => x.Action == Issued).ToDictionary(x => x.SubjectId);
        var result = new List<TaxCertificateView>();
        foreach (var row in requests)
        {
            var snapshot = JsonSerializer.Deserialize<RequestSnapshot>(row.AfterJson ?? "null");
            if (snapshot is null || snapshot.ReceiptId.ToString("D") != row.SubjectId)
                throw new InvalidOperationException("Invalid certificate request.");
            if (company.HasValue && snapshot.CompanyId != company.Value) continue;
            issued.TryGetValue(row.SubjectId, out var issuedRow);
            var letter = issuedRow is null ? null : ReadIssued(issuedRow);
            if (letter is not null && (letter.RequestId != row.Id || issuedRow!.OrganizationId != row.OrganizationId
                || issuedRow.ProjectId != row.ProjectId))
                throw new InvalidOperationException("Invalid certificate issuance.");
            result.Add(new(snapshot.ReceiptId, snapshot.CompanyName, snapshot.NationalIdentifier, snapshot.OrganizationName,
                snapshot.ProjectTitle, snapshot.AmountRial.ToString(CultureInfo.InvariantCulture), row.OccurredAtUtc,
                letter?.LetterNumber, issuedRow?.OccurredAtUtc, corrected.Contains(DirectFinancialCorrection.Receipt + ":" + row.SubjectId)));
        }
        return result;
    }
}
