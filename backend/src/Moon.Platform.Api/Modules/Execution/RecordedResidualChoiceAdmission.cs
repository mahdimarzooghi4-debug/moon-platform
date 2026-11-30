using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Funding;

namespace Moon.Platform.Api.Modules.Execution;

public sealed class RecordedResidualChoiceAdmission(MoonDbContext db, StoppagePublication publication)
    : IResidualChoiceAdmission
{
    private const string Viewed = "funding.residual.notice_viewed";

    private async Task<string?> FindContributorAsync(ClaimsPrincipal caller, Guid projectId, CancellationToken ct)
    {
        if (RecordedCheckoutStatusAccess.ReadSubject(caller) is null) return null;
        var reservations = await (
            from reservation in db.DirectContributionReservations.AsNoTracking()
            join resolution in db.DirectReservationResolutions.AsNoTracking() on reservation.Id equals resolution.ReservationId
            join receipt in db.DirectFundingReceipts.AsNoTracking() on resolution.ReceiptId equals (Guid?)receipt.Id
            where reservation.ProjectId == projectId && receipt.ProjectId == projectId
                && receipt.ContributorRef == reservation.ContributorRef && receipt.ContributorKind == reservation.ContributorKind
                && receipt.OrganizationId == reservation.OrganizationId && receipt.AmountRial == reservation.AmountRial
                && receipt.ProjectVersionId == reservation.ProjectVersionId && receipt.AssociationId == reservation.AssociationId
                && receipt.AccountRef == reservation.AccountRef && receipt.AccountVerificationEventId == reservation.AccountVerificationEventId
                && receipt.ReceivedAtUtc >= reservation.ReservedAtUtc
            select reservation).ToListAsync(ct);
        var owned = new HashSet<string>(StringComparer.Ordinal);
        var access = new RecordedCheckoutStatusAccess();
        foreach (var reservation in reservations)
            if (await access.CanReadAsync(caller, reservation, db, ct))
                owned.Add($"{reservation.ContributorKind}:{reservation.ContributorRef:D}");
        return owned.Count == 1 ? owned.Single() : null;
    }

    internal async Task<DateTimeOffset?> RecordViewAsync(ClaimsPrincipal caller, Guid projectId, CancellationToken ct)
    {
        await using var tx = await db.Database.BeginTransactionAsync(ct);
        await db.Database.ExecuteSqlInterpolatedAsync($"SELECT 1 FROM moon.projects WHERE \"Id\"={projectId} FOR UPDATE", ct);
        var subject = RecordedCheckoutStatusAccess.ReadSubject(caller);
        if (subject is null) return null;
        var contributor = await FindContributorAsync(caller, projectId, ct);
        if (contributor is null || await publication.ReadPublicAsync(projectId, ct) is null) return null;

        var views = await ReadViewsAsync(projectId, contributor, ct);
        if (views.Count != 0)
            return views.Count == 1 && views[0].ActorSubject == subject ? views[0].OccurredAtUtc.AddDays(5) : null;
        var key = projectId.ToString("D");
        var id = await new AuditWriter(db).AppendAsync(new AuditWriteRequest(
            subject, Viewed, "residual_notice", contributor,
            Guid.NewGuid().ToString("D"), ProjectId: key), ct);
        var viewedAt = await db.AuditEvents.AsNoTracking().Where(row => row.Id == id).Select(row => row.OccurredAtUtc).SingleAsync(ct);
        await tx.CommitAsync(ct);
        return viewedAt.AddDays(5);
    }

    public async Task<VerifiedResidualChoice?> VerifyAsync(ClaimsPrincipal caller, ResidualChoiceCommand command,
        CancellationToken cancellationToken)
    {
        if (db.Database.CurrentTransaction is null) return null;
        var contributor = await FindContributorAsync(caller, command.ProjectId, cancellationToken);
        if (contributor is null || await publication.ReadPublicAsync(command.ProjectId, cancellationToken) is null) return null;
        var views = await ReadViewsAsync(command.ProjectId, contributor, cancellationToken);
        var subject = RecordedCheckoutStatusAccess.ReadSubject(caller);
        if (views.Count != 1 || subject is null || views[0].ActorSubject != subject) return null;
        return new(command, subject, contributor, views[0].Id.ToString("D"), views[0].OccurredAtUtc.AddDays(5));
    }

    public async Task<bool> IsDestinationEligibleAsync(Guid projectId, MoonDbContext context, CancellationToken cancellationToken)
    {
        var snapshot = await DirectFundingClosure.ReadSnapshotAsync(context, projectId, cancellationToken);
        if (snapshot is null) return false;
        var now = DateTimeOffset.UtcNow;
        return now < FundingCalendar.ClosesAtUtc(snapshot.PublishedAtUtc)
            && (snapshot.ReservedWindowEndUtc is not DateTimeOffset cutoff || now < cutoff)
            && await context.Organizations.AsNoTracking().AnyAsync(row => row.Id == snapshot.OrganizationId
                && row.Status == "active", cancellationToken);
    }

    private Task<List<AuditEvent>> ReadViewsAsync(Guid projectId, string contributor, CancellationToken ct)
    {
        var project = projectId.ToString("D");
        return db.AuditEvents.AsNoTracking().Where(row => row.ProjectId == project && row.Action == Viewed
            && row.SubjectType == "residual_notice" && row.SubjectId == contributor).Take(2).ToListAsync(ct);
    }
}
