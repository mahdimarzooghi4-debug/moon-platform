using System.Globalization;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Execution;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record OrganizationBankEvidence(long AmountRial, DateTimeOffset OccurredAtUtc,
    string TransactionReference, string Source, string SourceReference, bool StatementMatched);
public sealed record ManualOrganizationReceipt(Guid CommandId, string ContributorKind, Guid? CompanyId,
    string? Mobile, OrganizationBankEvidence Evidence);
public sealed record ManualOrganizationPayout(Guid CommandId, long StageOffsetRial, OrganizationBankEvidence Evidence);

public static class OrganizationBankRecording
{
    private sealed record VerifiedStatement(Guid AccountRef, Guid VerificationId, string Fingerprint,
        string Reference, string EvidenceReference);

    public static void MapOrganizationBankRecording(this IEndpointRouteBuilder endpoints)
    {
        const string prefix = "/api/v1/organization-panel/{organizationId:guid}/workspace";
        endpoints.MapGet(prefix + "/receipt-companies", CompaniesAsync).RequireAuthorization();
        endpoints.MapPost(prefix + "/projects/{projectId:guid}/record-receipt", RecordReceiptAsync).RequireAuthorization();
        endpoints.MapPost(prefix + "/projects/{projectId:guid}/release-requests/{reportId:guid}/record-payment",
            RecordPayoutAsync).RequireAuthorization();
    }

    private static async Task<IResult> CompaniesAsync(Guid organizationId, string? search, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAsync(db, caller, organizationId, "finance.receipt.verify", ct)) return Results.Forbid();
        var query = search?.Trim() ?? "";
        if (query.Length is < 2 or > 100) return Results.Ok(Array.Empty<object>());
        var results = await db.Organizations.AsNoTracking().Where(x => x.Type == "company" && x.Status == "active"
                && x.Name.Contains(query)).OrderBy(x => x.Name).ThenBy(x => x.Id).Take(20)
            .Select(x => new { x.Id, x.Name }).ToListAsync(ct);
        return Results.Ok(results);
    }

    public static async Task<IResult> RecordReceiptAsync(Guid organizationId, Guid projectId, ManualOrganizationReceipt input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!Valid(input.Evidence) || input.CommandId == Guid.Empty
            || input.ContributorKind is not ("INDIVIDUAL" or "COMPANY")
            || (input.ContributorKind == "COMPANY" && (input.CompanyId is null || !string.IsNullOrEmpty(input.Mobile)))
            || (input.ContributorKind == "INDIVIDUAL" && (input.CompanyId is not null
                || KeycloakAccountClient.NormalizeMobile(input.Mobile) is null)))
            return Results.BadRequest(new { code = "invalid_bank_receipt" });

        Guid versionId;
        Guid associationId;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (!await CanAsync(db, caller, organizationId, "finance.receipt.verify", ct)) return Results.Forbid();
            var baseline = await (
                from assignment in db.ProjectReceivingOrganizations.AsNoTracking()
                join version in db.ProjectVersions.AsNoTracking()
                    on new { assignment.ProjectId, VersionNumber = assignment.ReviewedVersionNumber }
                    equals new { version.ProjectId, version.VersionNumber }
                where assignment.ProjectId == projectId && assignment.RegisteredOrganizationId == organizationId
                select new { assignment.AssociationId, VersionId = version.Id }).SingleOrDefaultAsync(ct);
            if (baseline is null) return Results.NotFound();
            versionId = baseline.VersionId;
            associationId = baseline.AssociationId;
        }

        // The authorized operator attests the independently accessed bank statement.
        // Persist through the same receipt validation and locking as an integrated source.
        var evidenceId = input.CommandId;
        var result = await new DirectFundingReceiptCommands(db, new StatementReceiptAdmission(input))
            .RecordAsync(caller, new(projectId, organizationId, versionId, associationId, evidenceId, input.CommandId), ct);
        if (result.Code == "receipt_authority_required") return Results.Forbid();
        return result.Code == "recorded" ? Results.Ok(result) : Results.Conflict(result);
    }

    public static async Task<IResult> RecordPayoutAsync(Guid organizationId, Guid projectId, Guid reportId,
        ManualOrganizationPayout input, ClaimsPrincipal caller, HttpContext context, MoonDbContext db, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!Valid(input.Evidence) || input.CommandId == Guid.Empty || input.StageOffsetRial < 0)
            return Results.BadRequest(new { code = "invalid_bank_payment" });

        ExecutionPaymentIdentity? identity;
        AinehStageReleaseRequests.RequestBinding? release;
        await using (var tx = await db.Database.BeginTransactionAsync(ct))
        {
            if (!await CanAsync(db, caller, organizationId, "finance.payout.record", ct)) return Results.Forbid();
            identity = await ExecutionStartIdentity.ReadAsync(db, projectId, organizationId, ct);
            if (identity is null) return Results.NotFound();
            release = await AinehStageReleaseRequests.ReadAsync(db, identity, reportId, ct);
            if (release is null) return Results.Conflict(new { code = "stage_release_request_required" });
        }
        var result = await new DirectExecutionPayments(db, new StatementPayoutAdmission(input, reportId))
            .RecordAsync(caller, new(identity, null, release.StageNumber, input.CommandId, input.CommandId), ct);
        if (result.Code == "payout_authority_required") return Results.Forbid();
        return result.Code == "recorded" ? Results.Ok(result) : Results.Conflict(result);
    }

    private static async Task<bool> CanAsync(MoonDbContext db, ClaimsPrincipal caller, Guid organizationId,
        string capability, CancellationToken ct) =>
        (await new ScopedCapabilityService(db).AuthorizeAsync(caller,
            PrincipalDesignationHistory.OrganizationScope(organizationId), organizationId, capability, ct)).Allowed;

    private static bool Valid(OrganizationBankEvidence? value) => value is { AmountRial: > 0, StatementMatched: true }
        && value.OccurredAtUtc != default && value.OccurredAtUtc <= DateTimeOffset.UtcNow
        && value.Source is "statement" or "confirmation"
        && value.TransactionReference is { Length: > 0 and <= 100 }
        && CanonicalReference(value.TransactionReference) is { Length: > 0 and <= 100 }
        && value.SourceReference is { Length: > 0 and <= 120 } && !string.IsNullOrWhiteSpace(value.SourceReference)
        && !value.SourceReference.Any(char.IsControl);

    private static string CanonicalReference(string? reference) =>
        string.Concat((reference ?? "").Normalize(NormalizationForm.FormKC).Where(char.IsLetterOrDigit)
            .Select(c => CharUnicodeInfo.GetDecimalDigitValue(c) is >= 0 and <= 9
                ? (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)) : char.ToUpperInvariant(c)));

    private static async Task<VerifiedStatement?> ReadStatementAsync(MoonDbContext db, Guid organizationId,
        OrganizationBankEvidence evidence, CancellationToken ct)
    {
        var at = evidence.OccurredAtUtc.ToUniversalTime();
        var history = await db.OfficialAccountEvents.AsNoTracking().Where(x => x.OrganizationId == organizationId
                && x.OccurredAtUtc <= at).OrderBy(x => x.Revision).ToListAsync(ct);
        RecordedOfficialAccount account;
        try { account = OfficialAccountHistory.Replay(organizationId, history); }
        catch (Exception error) when (error is InvalidOperationException or OverflowException) { return null; }
        if (account.AccountRef is not Guid accountRef || account.VerificationEventId is not Guid verificationId)
            return null;
        var reference = CanonicalReference(evidence.TransactionReference);
        var fingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{accountRef:D}:{reference}")));
        return new(accountRef, verificationId, fingerprint, "bank-transaction:" + reference,
            evidence.Source + ":" + evidence.SourceReference.Trim());
    }

    private sealed class StatementReceiptAdmission(ManualOrganizationReceipt input) : IDirectReceiptAdmission
    {
        public async Task<VerifiedDirectReceipt?> VerifyAsync(ClaimsPrincipal caller, RecordDirectReceiptCommand command,
            MoonDbContext db, CancellationToken ct)
        {
            var statement = await ReadStatementAsync(db, command.OrganizationId, input.Evidence, ct);
            if (statement is null) return null;
            RegisteredIndividualContact? contact = null;
            Guid contributor;
            if (input.CompanyId is Guid company)
            {
                if (!await db.Organizations.AnyAsync(x => x.Id == company && x.Type == "company" && x.Status == "active", ct))
                    return null;
                contributor = company;
            }
            else
            {
                var mobile = KeycloakAccountClient.NormalizeMobile(input.Mobile)!;
                contributor = await IndividualReceiptContact.FindContributorAsync(db, command.ProjectId, mobile, ct) ?? Guid.NewGuid();
                contact = new(command.ProjectId, contributor, mobile,
                    IndividualReceiptContact.ManualBankSourcePrefix + statement.EvidenceReference);
            }
            return new(command.EvidenceId, command.ProjectId, command.OrganizationId, command.ExpectedVersionId,
                command.ExpectedAssociationId, statement.AccountRef, statement.VerificationId, contributor,
                input.ContributorKind, input.Evidence.AmountRial, input.Evidence.OccurredAtUtc.ToUniversalTime(),
                statement.Fingerprint, statement.Reference, statement.EvidenceReference, caller.FindFirstValue("sub")!, contact);
        }
    }

    private sealed class StatementPayoutAdmission(ManualOrganizationPayout input, Guid reportId) : IExecutionPaymentAdmission
    {
        public Task<VerifiedAdvanceTerms?> VerifyAdvanceAsync(ClaimsPrincipal caller, AuthorizeAdvanceCommand command,
            MoonDbContext db, CancellationToken ct) => Task.FromResult<VerifiedAdvanceTerms?>(null);

        public async Task<VerifiedExecutionPayment?> VerifyPaymentAsync(ClaimsPrincipal caller,
            RecordExecutionPaymentCommand command, MoonDbContext db, CancellationToken ct)
        {
            var release = await AinehStageReleaseRequests.ReadAsync(db, command.Identity, reportId, ct);
            if (release is null || release.StageNumber != command.StageSequence) return null;
            var statement = await ReadStatementAsync(db, command.Identity.OrganizationId, input.Evidence, ct);
            if (statement is null) return null;
            var startup = await db.Projects.Where(x => x.Id == command.Identity.ProjectId)
                .Select(x => x.OrganizationId).SingleAsync(ct);
            return new(command.CommandId, command.EvidenceId, command.Identity, null, command.StageSequence,
                startup, input.Evidence.AmountRial, input.StageOffsetRial, statement.AccountRef, statement.VerificationId,
                input.Evidence.OccurredAtUtc.ToUniversalTime(), statement.Fingerprint, statement.Reference,
                statement.EvidenceReference, caller.FindFirstValue("sub")!);
        }
    }
}
