using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;

namespace Moon.Platform.Api.Modules.Funding;

public sealed record SetTaxCertificateIssuer(Guid? UserId, string EvidenceReference, Guid? ExpectedRevision);
public sealed record TaxCertificateIssuerOption(Guid UserId, string? Name);

public static class TaxCertificateIssuerSettings
{
    private const string Action = "tax_certificate.issuer_recorded";
    private const string Capability = "certificate.issuer.record";
    private sealed record Designation(Guid? UserId, string EvidenceReference);
    private sealed record Candidate(Guid UserId, string? Name, string Subject);

    public static void MapTaxCertificateIssuerSettings(this IEndpointRouteBuilder endpoints)
    {
        const string admin = "/api/v1/admin-panel/organizations/{organizationId:guid}/certificate-issuer";
        const string organization = "/api/v1/organization-panel/{organizationId:guid}/workspace/certificate-issuer";
        endpoints.MapGet(admin, AdminAsync).RequireAuthorization();
        endpoints.MapPost(admin, SetAsync).RequireAuthorization();
        endpoints.MapPost(admin + "/signature", SetSignatureAsync).RequireAuthorization();
        endpoints.MapGet(organization, OrganizationAsync).RequireAuthorization();
    }

    private static async Task<IResult> AdminAsync(Guid organizationId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAdminAsync(db,caller,ct)) return Results.Forbid();
        if (!await IsEmdadAsync(db,configuration,organizationId,ct)) return Results.NotFound();
        await LockAsync(db,organizationId,ct);
        var record = await LatestAsync(db,organizationId,ct);
        var candidates = await CandidatesAsync(db,organizationId,ct);
        var selected = Resolve(record,candidates,configuration,organizationId);
        var signature = await LatestSignatureAsync(db, organizationId, ct);
        var active = await ActiveSignatureAsync(db, organizationId, configuration, ct);
        return Results.Ok(new { revision = record?.Id, selectedUserId = selected?.UserId,
            signatureRevision = signature?.Id, signatureApproved = active is not null,
            signatureTitle = active?.Title, signatureDigest = active?.Digest,
            issuerName = selected?.Name, hasIssuer = selected is not null,
            candidates = candidates.Select(x => new TaxCertificateIssuerOption(x.UserId,x.Name)) });
    }

    private static async Task<IResult> OrganizationAsync(Guid organizationId, ClaimsPrincipal caller, HttpContext context,
        MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        if (!(await OrganizationPanelEndpoints.GetContextsAsync(caller,db,ct)).Any(x => x.OrganizationId == organizationId))
            return Results.Forbid();
        var supported = await IsEmdadAsync(db,configuration,organizationId,ct);
        var issuer = supported ? Resolve(await LatestAsync(db,organizationId,ct),
            await CandidatesAsync(db,organizationId,ct),configuration,organizationId) : null;
        return Results.Ok(new { supported, issuerName = issuer?.Name, hasIssuer = issuer is not null,
            signatureApproved = supported && await ActiveSignatureAsync(db, organizationId, configuration, ct) is not null });
    }

    public static async Task<IResult> SetAsync(Guid organizationId, SetTaxCertificateIssuer input, ClaimsPrincipal caller,
        HttpContext context, MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        var evidence = input.EvidenceReference?.Trim();
        if (input.UserId == Guid.Empty || evidence is not { Length: > 0 and <= 120 } || evidence.Any(char.IsControl))
            return Results.BadRequest();
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAdminAsync(db,caller,ct)) return Results.Forbid();
        if (!await IsEmdadAsync(db,configuration,organizationId,ct)) return Results.NotFound();
        await LockAsync(db,organizationId,ct);
        var prior = await LatestAsync(db,organizationId,ct);
        if (prior?.Id != input.ExpectedRevision) return Results.Conflict();
        if (input.UserId.HasValue && !(await CandidatesAsync(db,organizationId,ct)).Any(x => x.UserId == input.UserId))
            return Results.BadRequest();
        var key = organizationId.ToString("D");
        await new AuditWriter(db).AppendAsync(new AuditWriteRequest(caller.FindFirstValue("sub")!, Action,
            "tax_certificate_issuer", key, Guid.NewGuid().ToString("D"), OrganizationId: key,
            BeforeJson: prior?.AfterJson, AfterJson: JsonSerializer.Serialize(new Designation(input.UserId,evidence))),ct);
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    private const string SignatureSubject = "tax_certificate_signature";
    private const string SignatureApproved = "tax_certificate.signature_approved";
    private const string SignatureRevoked = "tax_certificate.signature_revoked";
    public sealed record SignatureChange(Guid ExpectedIssuerRevision, Guid? ExpectedSignatureRevision,
        bool Approve, string? Title, string EvidenceReference, string? PngBase64);
    private sealed record SignatureSnapshot(Guid IssuerRevision, Guid UserId, string Name, string Title,
        string Digest, string EvidenceReference);

    private static Task<AuditEvent?> LatestSignatureAsync(MoonDbContext db, Guid organizationId, CancellationToken ct)
    {
        var key = organizationId.ToString("D");
        return db.AuditEvents.AsNoTracking().Where(x => x.SubjectType == SignatureSubject
            && x.SubjectId == key && x.OrganizationId == key)
            .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
    }

    public static async Task<IResult> SetSignatureAsync(Guid organizationId, SignatureChange input,
        ClaimsPrincipal caller, HttpContext context, MoonDbContext db, IConfiguration configuration, CancellationToken ct)
    {
        context.Response.Headers.CacheControl = "no-store";
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        if (!await CanAdminAsync(db, caller, ct)) return Results.Forbid();
        var evidence = input.EvidenceReference?.Trim();
        var title = input.Title?.Trim();
        if (evidence is not { Length: > 0 and <= 120 } || evidence.Any(char.IsControl)
            || (input.Approve && (title is not { Length: > 0 and <= 120 } || title.Any(char.IsControl)))
            || (!input.Approve && (input.PngBase64 is not null || input.Title is not null)))
            return Results.BadRequest();
        if (!await IsEmdadAsync(db, configuration, organizationId, ct)) return Results.NotFound();
        await LockAsync(db, organizationId, ct);
        if (!await CanAdminAsync(db, caller, ct)) return Results.Forbid();
        var designation = await LatestAsync(db, organizationId, ct);
        var latest = await LatestSignatureAsync(db, organizationId, ct);
        if (designation?.Id != input.ExpectedIssuerRevision || latest?.Id != input.ExpectedSignatureRevision)
            return Results.Conflict();
        var issuer = Resolve(designation, await CandidatesAsync(db, organizationId, ct), configuration, organizationId);
        if (issuer is null) return Results.Conflict();
        var key = organizationId.ToString("D");
        var actor = caller.FindFirstValue("sub")!;
        if (!input.Approve)
        {
            if (latest?.Action != SignatureApproved) return Results.Conflict();
            await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, SignatureRevoked, SignatureSubject,
                key, Guid.NewGuid().ToString("D"), OrganizationId: key,
                AfterJson: JsonSerializer.Serialize(new { previousRevision = latest.Id, evidenceReference = evidence })), ct);
        }
        else
        {
            if (string.IsNullOrWhiteSpace(issuer.Name)) return Results.Conflict();
            var bytes = TaxCertificateSignatureArtifact.Prepare(input.PngBase64);
            if (bytes is null) return Results.BadRequest();
            var digest = TaxCertificateSignatureArtifact.Digest(bytes);
            var id = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(actor, SignatureApproved, SignatureSubject,
                key, Guid.NewGuid().ToString("D"), OrganizationId: key,
                AfterJson: JsonSerializer.Serialize(new SignatureSnapshot(designation!.Id, issuer.UserId, issuer.Name,
                    title!, digest, evidence))), ct);
            db.Set<TaxCertificateSignatureArtifact>().Add(new TaxCertificateSignatureArtifact { RevisionId = id, Data = bytes });
            await db.SaveChangesAsync(ct);
        }
        await tx.CommitAsync(ct);
        return Results.Ok();
    }

    internal sealed record ActiveSignature(Guid RevisionId, string Name, string Title, string Digest);

    internal static async Task<ActiveSignature?> ActiveSignatureAsync(MoonDbContext db, Guid organizationId,
        IConfiguration configuration, CancellationToken ct)
    {
        var designation = await LatestAsync(db, organizationId, ct);
        if (designation is null) return null;
        var issuer = Resolve(designation, await CandidatesAsync(db, organizationId, ct), configuration, organizationId);
        var latest = await LatestSignatureAsync(db, organizationId, ct);
        if (issuer is null || latest?.Action != SignatureApproved) return null;
        var snapshot = JsonSerializer.Deserialize<SignatureSnapshot>(latest.AfterJson ?? "null");
        if (snapshot is null || snapshot.IssuerRevision != designation.Id || snapshot.UserId != issuer.UserId
            || snapshot.Name != issuer.Name) return null;
        var bytes = await db.Set<TaxCertificateSignatureArtifact>().AsNoTracking()
            .Where(x => x.RevisionId == latest.Id).Select(x => x.Data).SingleOrDefaultAsync(ct);
        if (bytes is null || TaxCertificateSignatureArtifact.Digest(bytes) != snapshot.Digest) return null;
        return new(latest.Id, snapshot.Name, snapshot.Title, snapshot.Digest);
    }

    // Historical document rendering must use the exact approved revision, not the current issuer.
    internal static async Task<byte[]?> ReadApprovedSignatureAsync(MoonDbContext db, Guid organizationId,
        Guid revision, string name, string title, string digest, CancellationToken ct)
    {
        var key = organizationId.ToString("D");
        var approval = await db.AuditEvents.AsNoTracking().SingleOrDefaultAsync(x => x.Id == revision
            && x.Action == SignatureApproved && x.SubjectType == SignatureSubject
            && x.SubjectId == key && x.OrganizationId == key, ct);
        if (approval is null) return null;
        var snapshot = JsonSerializer.Deserialize<SignatureSnapshot>(approval.AfterJson ?? "null");
        if (snapshot is null || snapshot.Name != name || snapshot.Title != title || snapshot.Digest != digest) return null;
        var bytes = await db.Set<TaxCertificateSignatureArtifact>().AsNoTracking()
            .Where(x => x.RevisionId == revision).Select(x => x.Data).SingleOrDefaultAsync(ct);
        return bytes is not null && TaxCertificateSignatureArtifact.Digest(bytes) == digest ? bytes : null;
    }

    internal static async Task<bool> IsEmdadAsync(MoonDbContext db, IConfiguration config, Guid organizationId, CancellationToken ct)
    {
        var legacyEmdad = Guid.TryParse(config["TaxCertificates:EmdadOrganizationId"],out var id) && id == organizationId;
        return await db.Organizations.AsNoTracking().AnyAsync(x => x.Id == organizationId && x.Status == "active"
            && (x.Type == "emdad" || (legacyEmdad && x.Type == "supervisor")),ct);
    }

    internal static async Task<bool> AllowedAsync(MoonDbContext db, IConfiguration config, Guid organizationId,
        ClaimsPrincipal caller, CancellationToken ct)
    {
        if (!await IsEmdadAsync(db,config,organizationId,ct)) return false;
        var issuer = Resolve(await LatestAsync(db,organizationId,ct),await CandidatesAsync(db,organizationId,ct),config,organizationId);
        return issuer is not null && caller.FindAll("sub").Select(x => x.Value).SequenceEqual([issuer.Subject]);
    }

    internal static Task LockAsync(MoonDbContext db, Guid organizationId, CancellationToken ct) =>
        db.Database.ExecuteSqlInterpolatedAsync(
            $"SELECT pg_advisory_xact_lock(hashtextextended({"moon.tax-certificate:" + organizationId.ToString("D")},0))",ct);

    private static async Task<bool> CanAdminAsync(MoonDbContext db, ClaimsPrincipal caller, CancellationToken ct) =>
        (await new ScopedCapabilityService(db).AuthorizeAsync(caller,"moon",null,Capability,ct)).Allowed;

    private static Task<AuditEvent?> LatestAsync(MoonDbContext db, Guid organizationId, CancellationToken ct)
    {
        var key = organizationId.ToString("D");
        return db.AuditEvents.AsNoTracking().Where(x => x.Action == Action && x.SubjectType == "tax_certificate_issuer"
            && x.SubjectId == key && x.OrganizationId == key)
            .OrderByDescending(x => x.OccurredAtUtc).ThenByDescending(x => x.Id).FirstOrDefaultAsync(ct);
    }

    private static Task<List<Candidate>> CandidatesAsync(MoonDbContext db, Guid organizationId, CancellationToken ct) =>
        (from user in db.Users.AsNoTracking()
         join member in db.Memberships.AsNoTracking() on user.Id equals member.UserId
         join role in db.Roles.AsNoTracking() on member.RoleId equals role.Id
         where user.IsActive && member.IsActive && member.OrganizationId == organizationId
             && ((role.Id == SystemRoles.OrganizationManagerId && role.Code == AccountRoleContract.OrganizationManager)
                 || (role.Id == SystemRoles.SupervisorId && role.Code == SystemRoles.Supervisor))
         select new { user.Id, user.DisplayName, user.ExternalSubject }).Distinct()
         .OrderBy(x => x.DisplayName).ThenBy(x => x.Id)
         .Select(x => new Candidate(x.Id,x.DisplayName,x.ExternalSubject)).ToListAsync(ct);

    private static Candidate? Resolve(AuditEvent? latest, List<Candidate> candidates, IConfiguration config, Guid organizationId)
    {
        if (latest is not null)
        {
            var current = JsonSerializer.Deserialize<Designation>(latest.AfterJson ?? "null");
            return current?.UserId is Guid user ? candidates.SingleOrDefault(x => x.UserId == user) : null;
        }
        var originalSubject = config["TaxCertificates:AuthorizedIssuerSubject"];
        return Guid.TryParse(config["TaxCertificates:EmdadOrganizationId"],out var emdad) && emdad == organizationId
            ? candidates.SingleOrDefault(x => x.Subject == originalSubject)
            : null;
    }
}
