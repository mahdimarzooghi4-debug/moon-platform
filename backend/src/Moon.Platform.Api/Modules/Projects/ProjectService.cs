using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Evaluations;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.StartupRegistration;

namespace Moon.Platform.Api.Modules.Projects;

public interface IProjectService
{
    Task<ProjectOperationResult> CreateAsync(
        Guid organizationId,
        string title,
        string description,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> CreateAsync(
        Guid organizationId,
        string title,
        string description,
        long? fundingTargetMinor,
        string? fundingTargetCurrency,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default,
        string? proposalDataJson = null,
        ProjectCoverChange? cover = null, ProjectPrivateDocumentChange? privateDocument = null);

    Task<ProjectOperationResult> AddVersionAsync(
        Guid projectId,
        string title,
        string description,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> AddVersionAsync(
        Guid projectId,
        string title,
        string description,
        long? fundingTargetMinor,
        string? fundingTargetCurrency,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default,
        string? proposalDataJson = null,
        ProjectCoverChange? cover = null, Guid? expectedVersionId = null, ProjectPrivateDocumentChange? privateDocument = null);

    Task<IReadOnlyList<ProjectView>> ListForOrganizationAsync(
        Guid organizationId,
        string actorSubject,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> SubmitAsync(
        Guid projectId,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> SubmitCompletePlanAsync(
        Guid projectId, Guid expectedVersionId, string actorSubject, string correlationId,
        string? ipAddress, CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> PublishAsync(
        Guid projectId,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> GetAsync(
        Guid projectId,
        string actorSubject,
        CancellationToken cancellationToken = default);
}

public sealed class ProjectService(MoonDbContext dbContext, IAuditWriter auditWriter) : IProjectService
{
    public Task<ProjectOperationResult> CreateAsync(
        Guid organizationId,
        string title,
        string description,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default) =>
        CreateAsync(
            organizationId,
            title,
            description,
            null,
            null,
            actorSubject,
            correlationId,
            ipAddress,
            cancellationToken);

    public async Task<ProjectOperationResult> CreateAsync(
        Guid organizationId,
        string title,
        string description,
        long? fundingTargetMinor,
        string? fundingTargetCurrency,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default,
        string? proposalDataJson = null,
        ProjectCoverChange? cover = null, ProjectPrivateDocumentChange? privateDocument = null)
    {
        var validation = ValidateVersionInput(title, description, fundingTargetMinor, fundingTargetCurrency, out var normalizedCurrency);
        if (validation is not null)
        {
            return validation;
        }

        if (!await HasActiveOrganizationAccessAsync(actorSubject, organizationId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_access_denied", "Active organization membership is required.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var prepared = cover is null ? (Valid: true, Data: (byte[]?)null) : await ProjectCover.PrepareAsync(cover, cancellationToken);
        if (!prepared.Valid) return ProjectOperationResult.Failure("invalid_project_cover", "Invalid project cover image.");
        var document = ProjectPrivateDocument.Prepare(privateDocument);
        if (!document.Valid) return InvalidPrivateDocument();
        var project = new Project
        {
            OrganizationId = organizationId,
            CreatedBySubject = actorSubject
        };
        var version = new ProjectVersion
        {
            ProjectId = project.Id,
            VersionNumber = 1,
            Title = title.Trim(),
            Description = description.Trim(),
            ProposalDataJson = proposalDataJson,
            PrivateDocumentDigest = document.Data is null ? null : ProjectCover.Digest(document.Data),
            CoverImageDigest = prepared.Data is null ? null : ProjectCover.Digest(prepared.Data),
            FundingTargetMinor = fundingTargetMinor,
            FundingTargetCurrency = normalizedCurrency,
            CreatedBySubject = actorSubject
        };

        dbContext.Projects.Add(project);
        dbContext.ProjectVersions.Add(version);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (prepared.Data is not null)
            dbContext.Set<ProjectCoverImage>().Add(new() { VersionId = version.Id, Data = prepared.Data });
        if (document.Data is not null)
            dbContext.Set<ProjectPrivateDocument>().Add(new() { VersionId = version.Id, Data = document.Data });
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject,
            "project.created",
            "project",
            project.Id.ToString(),
            correlationId,
            organizationId.ToString(),
            project.Id.ToString(),
            AfterJson: JsonSerializer.Serialize(new
            {
                ProjectId = project.Id,
                project.OrganizationId,
                project.Status,
                project.CurrentVersionNumber,
                VersionId = version.Id,
                version.VersionNumber,
                version.FundingTargetMinor,
                version.FundingTargetCurrency,
                version.CoverImageDigest
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    public Task<ProjectOperationResult> AddVersionAsync(
        Guid projectId,
        string title,
        string description,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default) =>
        AddVersionAsync(
            projectId,
            title,
            description,
            null,
            null,
            actorSubject,
            correlationId,
            ipAddress,
            cancellationToken);

    public async Task<ProjectOperationResult> AddVersionAsync(
        Guid projectId,
        string title,
        string description,
        long? fundingTargetMinor,
        string? fundingTargetCurrency,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default,
        string? proposalDataJson = null,
        ProjectCoverChange? cover = null, Guid? expectedVersionId = null, ProjectPrivateDocumentChange? privateDocument = null)
    {
        var validation = ValidateVersionInput(title, description, fundingTargetMinor, fundingTargetCurrency, out var normalizedCurrency);
        if (validation is not null)
        {
            return validation;
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var project = await LockProjectAsync(projectId, cancellationToken);
        if (project is null)
        {
            return ProjectOperationResult.Failure("project_not_found", "Project was not found.");
        }

        if (!await HasActiveOrganizationAccessAsync(actorSubject, project.OrganizationId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_access_denied", "Active organization membership is required.");
        }

        if (!string.Equals(project.Status, ProjectStatuses.Draft, StringComparison.Ordinal))
        {
            return ProjectOperationResult.Failure("project_version_locked", "Only draft projects can receive a new version.");
        }

        var currentVersion = await dbContext.ProjectVersions.SingleAsync(
            x => x.ProjectId == project.Id && x.VersionNumber == project.CurrentVersionNumber,
            cancellationToken);

        await dbContext.Entry(currentVersion).ReloadAsync(cancellationToken);
        if (expectedVersionId.HasValue && currentVersion.Id != expectedVersionId.Value)
            return ProjectOperationResult.Failure("project_version_changed", "The reviewed draft version has changed.");
        byte[]? coverData = null;
        if (cover is not null)
        {
            var prepared = await ProjectCover.PrepareAsync(cover, cancellationToken);
            if (!prepared.Valid) return ProjectOperationResult.Failure("invalid_project_cover", "Invalid project cover image.");
            coverData = prepared.Data;
        }
        else if (currentVersion.CoverImageDigest is not null)
        {
            coverData = await dbContext.Set<ProjectCoverImage>().AsNoTracking().Where(x => x.VersionId == currentVersion.Id)
                .Select(x => x.Data).SingleOrDefaultAsync(cancellationToken);
            if (!ProjectCover.Matches(currentVersion.CoverImageDigest, coverData))
                return ProjectOperationResult.Failure("project_cover_integrity_failed", "Existing cover could not be verified.");
        }
        if (!currentVersion.IsLocked)
        {
            currentVersion.IsLocked = true;
            currentVersion.LockedAtUtc = DateTimeOffset.UtcNow;
        }

        var document = ProjectPrivateDocument.Prepare(privateDocument);
        if (!document.Valid) return InvalidPrivateDocument();
        var documentData = document.Data;
        if (privateDocument is null && currentVersion.PrivateDocumentDigest is not null)
        {
            documentData = await ReadPrivateDocumentAsync(currentVersion.Id, cancellationToken);
            if (!ProjectPrivateDocument.Matches(currentVersion.PrivateDocumentDigest, documentData))
                return PrivateDocumentIntegrityFailure();
        }

        var nextVersionNumber = project.CurrentVersionNumber + 1;
        var nextVersion = new ProjectVersion
        {
            ProjectId = project.Id,
            VersionNumber = nextVersionNumber,
            Title = title.Trim(),
            Description = description.Trim(),
            ProposalDataJson = proposalDataJson,
            PrivateDocumentDigest = documentData is null ? null : ProjectCover.Digest(documentData),
            CoverImageDigest = coverData is null ? null : ProjectCover.Digest(coverData),
            FundingTargetMinor = fundingTargetMinor,
            FundingTargetCurrency = normalizedCurrency,
            CreatedBySubject = actorSubject
        };
        project.CurrentVersionNumber = nextVersionNumber;
        dbContext.ProjectVersions.Add(nextVersion);
        await dbContext.SaveChangesAsync(cancellationToken);
        if (coverData is not null)
            dbContext.Set<ProjectCoverImage>().Add(new() { VersionId = nextVersion.Id, Data = coverData });
        if (documentData is not null)
            dbContext.Set<ProjectPrivateDocument>().Add(new() { VersionId = nextVersion.Id, Data = documentData });
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject,
            "project.version.created",
            "project_version",
            nextVersion.Id.ToString(),
            correlationId,
            project.OrganizationId.ToString(),
            project.Id.ToString(),
            AfterJson: JsonSerializer.Serialize(new
            {
                nextVersion.Id,
                nextVersion.VersionNumber,
                nextVersion.FundingTargetMinor,
                nextVersion.FundingTargetCurrency,
                nextVersion.CoverImageDigest,
                previousVersionLocked = currentVersion.VersionNumber
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    // Historical internal workflow retained for existing regression fixtures.
    // The authenticated HTTP endpoint exclusively uses SubmitCompletePlanAsync.
    public Task<ProjectOperationResult> SubmitAsync(
        Guid projectId, string actorSubject, string correlationId, string? ipAddress,
        CancellationToken cancellationToken = default) =>
        SubmitCoreAsync(projectId, null, false, actorSubject, correlationId, ipAddress, cancellationToken);

    public Task<ProjectOperationResult> SubmitCompletePlanAsync(
        Guid projectId, Guid expectedVersionId, string actorSubject, string correlationId,
        string? ipAddress, CancellationToken cancellationToken = default) =>
        SubmitCoreAsync(projectId, expectedVersionId, true, actorSubject, correlationId, ipAddress, cancellationToken);

    private async Task<ProjectOperationResult> SubmitCoreAsync(
        Guid projectId, Guid? expectedVersionId, bool requireCompletePlan, string actorSubject,
        string correlationId, string? ipAddress, CancellationToken cancellationToken)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var project = await LockProjectAsync(projectId, cancellationToken);
        if (project is null)
        {
            return ProjectOperationResult.Failure("project_not_found", "Project was not found.");
        }

        if (!await HasActiveOrganizationAccessAsync(actorSubject, project.OrganizationId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_access_denied", "Active organization membership is required.");
        }

        if (!string.Equals(project.Status, ProjectStatuses.Draft, StringComparison.Ordinal))
        {
            return ProjectOperationResult.Failure("project_invalid_state", "Only draft projects can be submitted.");
        }

        var currentVersion = await dbContext.ProjectVersions.SingleAsync(
            x => x.ProjectId == project.Id && x.VersionNumber == project.CurrentVersionNumber,
            cancellationToken);
        if (requireCompletePlan)
        {
            // Read PostgreSQL's persisted jsonb representation, even if this context tracked the draft.
            await dbContext.Entry(currentVersion).ReloadAsync(cancellationToken);
            if (currentVersion.Id != expectedVersionId)
                return ProjectOperationResult.Failure("project_version_changed", "The reviewed draft version has changed.");
            if (currentVersion.PrivateDocumentDigest is not null
                && !ProjectPrivateDocument.Matches(currentVersion.PrivateDocumentDigest,
                    await ReadPrivateDocumentAsync(currentVersion.Id, cancellationToken)))
                return PrivateDocumentIntegrityFailure();
            if (currentVersion.CoverImageDigest is not null)
            {
                var bytes = await dbContext.Set<ProjectCoverImage>().AsNoTracking().Where(x => x.VersionId == currentVersion.Id)
                    .Select(x => x.Data).SingleOrDefaultAsync(cancellationToken);
                if (!ProjectCover.Matches(currentVersion.CoverImageDigest, bytes))
                    return ProjectOperationResult.Failure("project_cover_integrity_failed", "Project cover could not be verified.");
            }
            var error = CompleteProjectPlan.ValidateForSubmission(currentVersion);
            if (error is not null)
                return ProjectOperationResult.Failure("project_plan_incomplete", error);
        }
        if (!currentVersion.IsLocked)
        {
            currentVersion.IsLocked = true;
            currentVersion.LockedAtUtc = DateTimeOffset.UtcNow;
        }

        project.Status = ProjectStatuses.Submitted;
        project.SubmittedAtUtc = DateTimeOffset.UtcNow;
        if (requireCompletePlan)
            dbContext.OutboxMessages.Add(RegistrationSmsNotice.CreateProjectSubmission(currentVersion.Id, actorSubject, correlationId));
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject,
            "project.submitted",
            "project",
            project.Id.ToString(),
            correlationId,
            project.OrganizationId.ToString(),
            project.Id.ToString(),
            BeforeJson: JsonSerializer.Serialize(new { status = ProjectStatuses.Draft }),
            AfterJson: JsonSerializer.Serialize(new
            {
                project.Status,
                project.SubmittedAtUtc,
                project.CurrentVersionNumber,
                currentVersion.IsLocked,
                VersionId = currentVersion.Id,
                PlanDigest = requireCompletePlan ? ProjectPlanFingerprint.Compute(currentVersion) : null,
                currentVersion.FundingTargetMinor,
                currentVersion.FundingTargetCurrency
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    public async Task<ProjectOperationResult> PublishAsync(
        Guid projectId,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        var project = await dbContext.Projects.SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
        if (project is null)
        {
            return ProjectOperationResult.Failure("project_not_found", "Project was not found.");
        }

        if (string.Equals(project.Status, ProjectStatuses.Published, StringComparison.Ordinal))
        {
            return ProjectOperationResult.Failure("project_already_published", "Project is already published.");
        }

        if (!string.Equals(project.Status, ProjectStatuses.Approved, StringComparison.Ordinal) || project.ApprovedAtUtc is null)
        {
            return ProjectOperationResult.Failure("project_publish_invalid_state", "Only approved projects can be published.");
        }

        var actorIsActive = await dbContext.Users.AsNoTracking()
            .AnyAsync(x => x.ExternalSubject == actorSubject && x.IsActive, cancellationToken);
        if (!actorIsActive)
        {
            return ProjectOperationResult.Failure("project_publish_actor_inactive", "Publisher must be an active synchronized user.");
        }

        var currentVersion = await dbContext.ProjectVersions.AsNoTracking().SingleAsync(
            x => x.ProjectId == project.Id && x.VersionNumber == project.CurrentVersionNumber,
            cancellationToken);
        if (!currentVersion.IsLocked || currentVersion.LockedAtUtc is null)
        {
            return ProjectOperationResult.Failure("project_publish_version_unlocked", "Current project version must be locked before publication.");
        }

        var decision = await dbContext.ProjectDecisions.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectId == project.Id, cancellationToken);
        if (decision is null || !string.Equals(decision.Outcome, ProjectDecisionOutcomes.Approve, StringComparison.Ordinal))
        {
            return ProjectOperationResult.Failure("project_publish_approval_missing", "Publication requires a recorded approval decision.");
        }

        var evaluation = await dbContext.ProjectEvaluations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == decision.EvaluationId, cancellationToken);
        if (evaluation is null
            || evaluation.Status != EvaluationStatuses.Completed
            || evaluation.HasConflict != false
            || evaluation.CompletedAtUtc is null
            || evaluation.ProjectId != project.Id
            || evaluation.ProjectVersionId != currentVersion.Id)
        {
            return ProjectOperationResult.Failure(
                "project_publish_evaluation_invalid",
                "Publication requires a completed conflict-free evaluation of the current locked version.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        project.Status = ProjectStatuses.Published;
        project.PublishedBySubject = actorSubject;
        project.PublishedAtUtc = DateTimeOffset.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);

        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject,
            "project.published",
            "project",
            project.Id.ToString(),
            correlationId,
            project.OrganizationId.ToString(),
            project.Id.ToString(),
            BeforeJson: JsonSerializer.Serialize(new { status = ProjectStatuses.Approved }),
            AfterJson: JsonSerializer.Serialize(new
            {
                project.Status,
                project.PublishedBySubject,
                project.PublishedAtUtc,
                CurrentVersionId = currentVersion.Id,
                currentVersion.VersionNumber,
                currentVersion.FundingTargetMinor,
                currentVersion.FundingTargetCurrency,
                EvaluationId = evaluation.Id,
                DecisionId = decision.Id
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    public async Task<ProjectOperationResult> GetAsync(
        Guid projectId,
        string actorSubject,
        CancellationToken cancellationToken = default)
    {
        var project = await dbContext.Projects.AsNoTracking().SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
        if (project is null)
        {
            return ProjectOperationResult.Failure("project_not_found", "Project was not found.");
        }

        if (!await HasActiveOrganizationAccessAsync(actorSubject, project.OrganizationId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_access_denied", "Active organization membership is required.");
        }

        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }


    public async Task<IReadOnlyList<ProjectView>> ListForOrganizationAsync(
        Guid organizationId,
        string actorSubject,
        CancellationToken cancellationToken = default)
    {
        if (!await HasActiveOrganizationAccessAsync(actorSubject, organizationId, cancellationToken))
        {
            throw new UnauthorizedAccessException("Active organization membership is required.");
        }

        var projects = await dbContext.Projects.AsNoTracking()
            .Where(x => x.OrganizationId == organizationId)
            .OrderByDescending(x => x.CreatedAtUtc)
            .ToListAsync(cancellationToken);

        var result = new List<ProjectView>(projects.Count);
        foreach (var project in projects)
        {
            result.Add(await BuildViewAsync(project, cancellationToken));
        }

        return result;
    }

    private Task<Project?> LockProjectAsync(Guid projectId, CancellationToken cancellationToken) =>
        dbContext.Projects.FromSqlInterpolated($"SELECT * FROM moon.projects WHERE \"Id\" = {projectId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);

    private async Task<bool> HasActiveOrganizationAccessAsync(
        string actorSubject,
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        return await (
            from membership in dbContext.Memberships.AsNoTracking()
            join user in dbContext.Users.AsNoTracking() on membership.UserId equals user.Id
            join organization in dbContext.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            join role in dbContext.Roles.AsNoTracking() on membership.RoleId equals role.Id
            where user.ExternalSubject == actorSubject
                  && user.IsActive
                  && membership.OrganizationId == organizationId
                  && membership.IsActive
                  && organization.Status == "active"
                  && organization.Type == "startup"
                  && role.Id == SystemRoles.StartupId
                  && role.Code == SystemRoles.Startup
            select membership.Id)
            .AnyAsync(cancellationToken);
    }

    private async Task<ProjectView> BuildViewAsync(Project project, CancellationToken cancellationToken)
    {
        var versionRows = await dbContext.ProjectVersions.AsNoTracking()
            .Where(x => x.ProjectId == project.Id)
            .OrderBy(x => x.VersionNumber)
            .ToListAsync(cancellationToken);
        var versions = versionRows.Select(x => new ProjectVersionView(
            x.Id,
            x.VersionNumber,
            x.Title,
            x.Description,
            ParseProposalData(x.ProposalDataJson),
            x.FundingTargetMinor,
            x.FundingTargetCurrency,
            x.IsLocked,
            x.CreatedBySubject,
            x.CreatedAtUtc,
            x.LockedAtUtc,
            x.CoverImageDigest,
            x.PrivateDocumentDigest)).ToList();

        return new ProjectView(
            project.Id,
            project.OrganizationId,
            project.Status,
            project.CurrentVersionNumber,
            project.CreatedBySubject,
            project.CreatedAtUtc,
            project.SubmittedAtUtc,
            project.ApprovedAtUtc,
            project.PublishedBySubject,
            project.PublishedAtUtc,
            versions);
    }

    private static JsonElement? ParseProposalData(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        using var document = JsonDocument.Parse(value);
        return document.RootElement.Clone();
    }

    private static ProjectOperationResult? ValidateVersionInput(
        string title,
        string description,
        long? fundingTargetMinor,
        string? fundingTargetCurrency,
        out string? normalizedCurrency)
    {
        normalizedCurrency = null;

        if (string.IsNullOrWhiteSpace(title) || title.Trim().Length > 200)
        {
            return ProjectOperationResult.Failure("project_invalid_title", "Title is required and must be at most 200 characters.");
        }

        if (description is null || description.Trim().Length > 8000)
        {
            return ProjectOperationResult.Failure("project_invalid_description", "Description must be at most 8000 characters.");
        }

        if (fundingTargetMinor is null && string.IsNullOrWhiteSpace(fundingTargetCurrency))
        {
            return null;
        }

        if (fundingTargetMinor is null || string.IsNullOrWhiteSpace(fundingTargetCurrency))
        {
            return ProjectOperationResult.Failure(
                "project_funding_target_incomplete",
                "Funding target amount and currency must be supplied together.");
        }

        if (fundingTargetMinor <= 0)
        {
            return ProjectOperationResult.Failure(
                "project_funding_target_invalid",
                "Funding target amount must be greater than zero.");
        }

        normalizedCurrency = fundingTargetCurrency.Trim().ToUpperInvariant();
        if (normalizedCurrency.Length != 3 || !normalizedCurrency.All(char.IsLetter))
        {
            return ProjectOperationResult.Failure(
                "project_funding_target_currency_invalid",
                "Funding target currency must be a three-letter alphabetic code.");
        }

        return null;
    }
    private Task<byte[]?> ReadPrivateDocumentAsync(Guid versionId, CancellationToken ct) =>
        dbContext.Set<ProjectPrivateDocument>().AsNoTracking().Where(x => x.VersionId == versionId)
            .Select(x => (byte[]?)x.Data).SingleOrDefaultAsync(ct);

    private static ProjectOperationResult InvalidPrivateDocument() =>
        ProjectOperationResult.Failure("invalid_project_private_document", "Invalid project PDF document.");

    private static ProjectOperationResult PrivateDocumentIntegrityFailure() =>
        ProjectOperationResult.Failure("project_private_document_integrity_failed", "Project PDF document could not be verified.");

}
