using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Common.Messaging;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Npgsql;

namespace Moon.Platform.Api.Modules.Funding;

public interface IFundingService
{
    Task<CommitmentOperationResult> CreateCommitmentAsync(
        Guid projectId,
        long amountMinor,
        string currency,
        string contributorType,
        Guid? contributorOrganizationId,
        string idempotencyKey,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);
}

public sealed class FundingService(
    MoonDbContext dbContext,
    IAuditWriter auditWriter,
    IOutboxWriter? outboxWriter = null) : IFundingService
{
    private readonly IOutboxWriter _outboxWriter = outboxWriter ?? new OutboxWriter(dbContext);

    public async Task<CommitmentOperationResult> CreateCommitmentAsync(
        Guid projectId,
        long amountMinor,
        string currency,
        string contributorType,
        Guid? contributorOrganizationId,
        string idempotencyKey,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        idempotencyKey = idempotencyKey.Trim();
        if (string.IsNullOrWhiteSpace(idempotencyKey) || idempotencyKey.Length > 128)
        {
            return CommitmentOperationResult.Failure(
                "commitment_invalid_idempotency_key",
                "Idempotency-Key is required and must be at most 128 characters.");
        }

        currency = currency.Trim().ToUpperInvariant();
        contributorType = contributorType?.Trim().ToLowerInvariant() ?? string.Empty;
        if (!FundingContributorTypes.IsValid(contributorType)
            || contributorType == FundingContributorTypes.Company && contributorOrganizationId is null
            || contributorType == FundingContributorTypes.Individual && contributorOrganizationId is not null)
        {
            return CommitmentOperationResult.Failure(
                "commitment_invalid_contributor_source",
                "Choose an individual contributor without an organization or a company with its registered organization.");
        }
        if (currency.Length != 3 || !currency.All(char.IsLetter))
        {
            return CommitmentOperationResult.Failure(
                "commitment_invalid_currency",
                "Currency must be a three-letter alphabetic code.");
        }

        if (amountMinor <= 0)
        {
            return CommitmentOperationResult.Failure(
                "commitment_invalid_amount",
                "Commitment amount must be greater than zero.");
        }

        var existing = await FindByIdempotencyKeyAsync(actorSubject, idempotencyKey, cancellationToken);
        if (existing is not null)
        {
            return ResolveReplay(existing, projectId, amountMinor, currency, contributorType, contributorOrganizationId);
        }

        var actorIsActive = await dbContext.Users.AsNoTracking()
            .AnyAsync(x => x.ExternalSubject == actorSubject && x.IsActive, cancellationToken);
        if (!actorIsActive)
        {
            return CommitmentOperationResult.Failure(
                "commitment_actor_inactive",
                "Commitment creator must be an active synchronized user.");
        }

        if (!await IsValidContributorSourceAsync(actorSubject, contributorType, contributorOrganizationId, cancellationToken))
        {
            return CommitmentOperationResult.Failure(
                "commitment_contributor_source_forbidden",
                "Contributor type must match an active company membership, or an individual account without an organization role.");
        }

        var project = await dbContext.Projects.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
        if (project is null)
        {
            return CommitmentOperationResult.Failure("project_not_found", "Project was not found.");
        }

        if (!string.Equals(project.Status, ProjectStatuses.Published, StringComparison.Ordinal)
            || project.PublishedAtUtc is null)
        {
            return CommitmentOperationResult.Failure(
                "commitment_project_not_published",
                "Funding commitments are accepted only for published projects.");
        }

        var commitment = new FundingCommitment
        {
            ProjectId = project.Id,
            CommittedBySubject = actorSubject,
            ContributorType = contributorType,
            ContributorOrganizationId = contributorOrganizationId,
            AmountMinor = amountMinor,
            Currency = currency,
            IdempotencyKey = idempotencyKey
        };

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        dbContext.FundingCommitments.Add(commitment);

        try
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (
            exception.InnerException is PostgresException { SqlState: PostgresErrorCodes.UniqueViolation })
        {
            await transaction.RollbackAsync(cancellationToken);
            dbContext.ChangeTracker.Clear();

            var raced = await FindByIdempotencyKeyAsync(actorSubject, idempotencyKey, cancellationToken);
            return raced is null
                ? CommitmentOperationResult.Failure(
                    "commitment_idempotency_conflict",
                    "Idempotency key was already consumed by another request.")
                : ResolveReplay(raced, projectId, amountMinor, currency, contributorType, contributorOrganizationId);
        }

        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject,
            "funding.committed",
            "funding_commitment",
            commitment.Id.ToString(),
            correlationId,
            project.OrganizationId.ToString(),
            project.Id.ToString(),
            AfterJson: JsonSerializer.Serialize(new
            {
                CommitmentId = commitment.Id,
                commitment.ProjectId,
                commitment.ContributorType,
                commitment.ContributorOrganizationId,
                commitment.AmountMinor,
                commitment.Currency,
                commitment.Status,
                commitment.CreatedAtUtc
            }),
            IpAddress: ipAddress), cancellationToken);

        var integrationEvent = new FundingCommittedEvent(
            commitment.Id,
            commitment.ProjectId,
            commitment.AmountMinor,
            commitment.Currency,
            commitment.CommittedBySubject,
            commitment.ContributorType!,
            commitment.ContributorOrganizationId,
            commitment.CreatedAtUtc);

        await _outboxWriter.EnqueueAsync(new OutboxWriteRequest(
            IntegrationEventTypes.FundingCommitted,
            "funding_commitment",
            commitment.Id.ToString(),
            $"funding-committed:{commitment.Id:N}",
            IntegrationEventSerialization.ToJson(integrationEvent),
            correlationId,
            commitment.CreatedAtUtc), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return CommitmentOperationResult.Success(ToView(commitment));
    }

    private async Task<FundingCommitment?> FindByIdempotencyKeyAsync(
        string actorSubject,
        string idempotencyKey,
        CancellationToken cancellationToken)
    {
        return await dbContext.FundingCommitments.AsNoTracking()
            .SingleOrDefaultAsync(
                x => x.CommittedBySubject == actorSubject && x.IdempotencyKey == idempotencyKey,
                cancellationToken);
    }

    private async Task<bool> IsValidContributorSourceAsync(string actorSubject, string contributorType,
        Guid? contributorOrganizationId, CancellationToken cancellationToken)
    {
        var activeMemberships =
            from user in dbContext.Users.AsNoTracking()
            join membership in dbContext.Memberships.AsNoTracking() on user.Id equals membership.UserId
            join organization in dbContext.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            join role in dbContext.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == actorSubject && user.IsActive && membership.IsActive
                && organization.Status == "active"
            select new { organization.Id, organization.Type, role.Code, RoleId = role.Id };

        if (contributorType == FundingContributorTypes.Company)
        {
            return await activeMemberships.AnyAsync(x => x.Id == contributorOrganizationId
                && x.Type == "company" && x.Code == SystemRoles.Company && x.RoleId == SystemRoles.CompanyId,
                cancellationToken);
        }

        return !await activeMemberships.AnyAsync(cancellationToken);
    }

    private static CommitmentOperationResult ResolveReplay(
        FundingCommitment existing,
        Guid projectId,
        long amountMinor,
        string currency,
        string contributorType,
        Guid? contributorOrganizationId)
    {
        if (existing.ProjectId != projectId
            || existing.AmountMinor != amountMinor
            || !string.Equals(existing.Currency, currency, StringComparison.Ordinal)
            || !string.Equals(existing.ContributorType, contributorType, StringComparison.Ordinal)
            || existing.ContributorOrganizationId != contributorOrganizationId)
        {
            return CommitmentOperationResult.Failure(
                "commitment_idempotency_conflict",
                "The same Idempotency-Key cannot be reused with a different commitment payload.");
        }

        return CommitmentOperationResult.Success(ToView(existing), replayed: true);
    }

    private static FundingCommitmentView ToView(FundingCommitment commitment) => new(
        commitment.Id,
        commitment.ProjectId,
        commitment.CommittedBySubject,
        commitment.ContributorType,
        commitment.ContributorOrganizationId,
        commitment.AmountMinor,
        commitment.Currency,
        commitment.Status,
        commitment.CreatedAtUtc,
        commitment.ReconciledAtUtc);
}
