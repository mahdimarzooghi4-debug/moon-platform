using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Mehrad;

namespace Moon.Platform.Api.Modules.Identity;

public enum MehradExistingLinkState
{
    Unlinked,
    Matched,
    Conflict,
    AccountUnavailable
}

public enum MehradAccountLinkOutcome
{
    Linked,
    AlreadyLinked,
    Conflict,
    MoonUserNotFound,
    MoonUserInactive,
    InvalidIdentity
}

/// <summary>
/// Domain operation only. A future route must first authenticate the Moon caller
/// through Keycloak and verify Mehrad's ID token; this service never issues sessions.
/// </summary>
public sealed class MehradAccountLinkService(MoonDbContext db, IAuditWriter audit)
{
    public Task<MehradAccountLinkOutcome> LinkExistingMoonUserAsync(
        ClaimsPrincipal authenticatedMoonPrincipal,
        MehradVerifiedIdentity verifiedMehradIdentity,
        Guid merchantId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(verifiedMehradIdentity);
        if (verifiedMehradIdentity.TokenExpiresAtUtc <= DateTimeOffset.UtcNow ||
            !Guid.TryParse(verifiedMehradIdentity.MehradSubject, out var subject))
            return Task.FromResult(MehradAccountLinkOutcome.InvalidIdentity);

        return LinkCoreAsync(authenticatedMoonPrincipal, subject, merchantId, correlationId, cancellationToken);
    }

    /// <summary>
    /// Only for a handoff already consumed from the server-side handoff store.
    /// The route must validate Keycloak authentication, same-origin confirmation
    /// and one-time proof before calling this method.
    /// </summary>
    public Task<MehradAccountLinkOutcome> LinkFromConsumedHandoffAsync(
        ClaimsPrincipal authenticatedMoonPrincipal,
        MehradHandoffIdentity consumedHandoff,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(consumedHandoff);
        return LinkCoreAsync(
            authenticatedMoonPrincipal,
            consumedHandoff.MehradSubject,
            consumedHandoff.MerchantId,
            correlationId,
            cancellationToken);
    }

    private async Task<MehradAccountLinkOutcome> LinkCoreAsync(
        ClaimsPrincipal authenticatedMoonPrincipal,
        Guid mehradSubject,
        Guid merchantId,
        string correlationId,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authenticatedMoonPrincipal);
        ArgumentException.ThrowIfNullOrWhiteSpace(correlationId);

        var keycloakSubject = authenticatedMoonPrincipal.FindFirst("sub")?.Value;
        if (authenticatedMoonPrincipal.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(keycloakSubject) ||
            merchantId == Guid.Empty ||
            mehradSubject == Guid.Empty)
            return MehradAccountLinkOutcome.InvalidIdentity;

        var user = await db.Users.SingleOrDefaultAsync(
            x => x.ExternalSubject == keycloakSubject, cancellationToken);
        if (user is null) return MehradAccountLinkOutcome.MoonUserNotFound;
        if (!user.IsActive) return MehradAccountLinkOutcome.MoonUserInactive;

        var linkedSubject = await db.MehradIdentityLinks.AsNoTracking()
            .SingleOrDefaultAsync(x => x.MerchantId == merchantId &&
                x.MehradSubject == mehradSubject, cancellationToken);
        if (linkedSubject is not null)
            return linkedSubject.UserId == user.Id
                ? MehradAccountLinkOutcome.AlreadyLinked
                : MehradAccountLinkOutcome.Conflict;

        var linkedUser = await db.MehradIdentityLinks.AsNoTracking()
            .AnyAsync(x => x.MerchantId == merchantId && x.UserId == user.Id, cancellationToken);
        if (linkedUser) return MehradAccountLinkOutcome.Conflict;

        var link = new MehradIdentityLink
        {
            MerchantId = merchantId,
            MehradSubject = mehradSubject,
            UserId = user.Id
        };
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        try
        {
            db.MehradIdentityLinks.Add(link);
            await db.SaveChangesAsync(cancellationToken);
            await audit.AppendAsync(new AuditWriteRequest(
                keycloakSubject,
                "identity.mehrad.linked",
                "mehrad_identity_link",
                link.Id.ToString("D"),
                correlationId,
                AfterJson: JsonSerializer.Serialize(new { link.Id, link.MerchantId, link.UserId })),
                cancellationToken);
            await transaction.CommitAsync(cancellationToken);
            return MehradAccountLinkOutcome.Linked;
        }
        catch (DbUpdateException ex) when
            (ex.InnerException is PostgresException pg && pg.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            // DB unique constraints win races; never move an existing link.
            await transaction.RollbackAsync(cancellationToken);
            db.ChangeTracker.Clear();
            return MehradAccountLinkOutcome.Conflict;
        }
    }

    /// <summary>Read-only match against the independently authenticated Moon account.
    /// Never grants access, creates an account or changes an existing link.</summary>
    public async Task<MehradExistingLinkState> InspectExistingLinkAsync(
        ClaimsPrincipal principal, Guid merchantId, Guid mehradSubject,
        CancellationToken cancellationToken = default)
    {
        var subject = principal.FindFirst("sub")?.Value;
        if (principal.Identity?.IsAuthenticated != true ||
            string.IsNullOrWhiteSpace(subject) || merchantId == Guid.Empty || mehradSubject == Guid.Empty)
            return MehradExistingLinkState.AccountUnavailable;

        var user = await db.Users.AsNoTracking().SingleOrDefaultAsync(
            x => x.ExternalSubject == subject && x.IsActive, cancellationToken);
        if (user is null) return MehradExistingLinkState.AccountUnavailable;

        var links = await db.MehradIdentityLinks.AsNoTracking()
            .Where(x => x.MerchantId == merchantId &&
                (x.MehradSubject == mehradSubject || x.UserId == user.Id))
            .ToListAsync(cancellationToken);
        if (links.Count == 0) return MehradExistingLinkState.Unlinked;
        return links.Count == 1 && links[0].UserId == user.Id &&
            links[0].MehradSubject == mehradSubject
            ? MehradExistingLinkState.Matched
            : MehradExistingLinkState.Conflict;
    }

    public async Task<Guid?> ResolveActiveMoonUserIdAsync(
        Guid merchantId, Guid mehradSubject, CancellationToken cancellationToken = default)
    {
        if (merchantId == Guid.Empty || mehradSubject == Guid.Empty) return null;

        // Resolution is not authorization or a Moon session.
        return await (
            from link in db.MehradIdentityLinks.AsNoTracking()
            join user in db.Users.AsNoTracking() on link.UserId equals user.Id
            where link.MerchantId == merchantId &&
                  link.MehradSubject == mehradSubject && user.IsActive
            select (Guid?)user.Id).SingleOrDefaultAsync(cancellationToken);
    }
}
