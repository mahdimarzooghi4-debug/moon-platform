using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Evaluations;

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
        string? proposalDataJson = null);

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
        string? proposalDataJson = null);

    Task<IReadOnlyList<ProjectView>> ListForOrganizationAsync(
        Guid organizationId,
        string actorSubject,
        CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> AssignReceivingOrganizationAsync(Guid projectId, Guid organizationId, string actorSubject, string correlationId, string? ipAddress, CancellationToken cancellationToken = default);

    Task<ProjectOperationResult> SubmitAsync(
        Guid projectId,
        string actorSubject,
        string correlationId,
        string? ipAddress,
        CancellationToken cancellationToken = default);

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
        string? proposalDataJson = null)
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
            FundingTargetMinor = fundingTargetMinor,
            FundingTargetCurrency = normalizedCurrency,
            CreatedBySubject = actorSubject
        };

        dbContext.Projects.Add(project);
        dbContext.ProjectVersions.Add(version);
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
                version.FundingTargetCurrency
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
        string? proposalDataJson = null)
    {
        var validation = ValidateVersionInput(title, description, fundingTargetMinor, fundingTargetCurrency, out var normalizedCurrency);
        if (validation is not null)
        {
            return validation;
        }

        var project = await dbContext.Projects.SingleOrDefaultAsync(x => x.Id == projectId, cancellationToken);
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

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var currentVersion = await dbContext.ProjectVersions.SingleAsync(
            x => x.ProjectId == project.Id && x.VersionNumber == project.CurrentVersionNumber,
            cancellationToken);

        if (!currentVersion.IsLocked)
        {
            currentVersion.IsLocked = true;
            currentVersion.LockedAtUtc = DateTimeOffset.UtcNow;
        }

        var nextVersionNumber = project.CurrentVersionNumber + 1;
        var nextVersion = new ProjectVersion
        {
            ProjectId = project.Id,
            VersionNumber = nextVersionNumber,
            Title = title.Trim(),
            Description = description.Trim(),
            ProposalDataJson = proposalDataJson,
            FundingTargetMinor = fundingTargetMinor,
            FundingTargetCurrency = normalizedCurrency,
            CreatedBySubject = actorSubject
        };
        project.CurrentVersionNumber = nextVersionNumber;
        dbContext.ProjectVersions.Add(nextVersion);
        await dbContext.SaveChangesAsync(cancellationToken);

        // A cover belongs to a version, so carry it forward when a draft gets a
        // new version. The startup can replace it on that new version afterward.
        var currentCover = await dbContext.ProjectCoverImages.AsNoTracking()
            .SingleOrDefaultAsync(x => x.ProjectVersionId == currentVersion.Id, cancellationToken);
        if (currentCover is not null)
        {
            dbContext.ProjectCoverImages.Add(new ProjectCoverImage
            {
                ProjectVersionId = nextVersion.Id,
                FileName = currentCover.FileName,
                ContentType = currentCover.ContentType,
                SizeBytes = currentCover.SizeBytes,
                ImageData = currentCover.ImageData.ToArray(),
                UpdatedAtUtc = currentCover.UpdatedAtUtc
            });
            await dbContext.SaveChangesAsync(cancellationToken);
        }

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
                previousVersionLocked = currentVersion.VersionNumber
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    public async Task<ProjectOperationResult> SubmitAsync(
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

        if (!await HasActiveOrganizationAccessAsync(actorSubject, project.OrganizationId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_access_denied", "Active organization membership is required.");
        }

        if (!string.Equals(project.Status, ProjectStatuses.Draft, StringComparison.Ordinal))
        {
            return ProjectOperationResult.Failure("project_invalid_state", "Only draft projects can be submitted.");
        }

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var currentVersion = await dbContext.ProjectVersions.SingleAsync(
            x => x.ProjectId == project.Id && x.VersionNumber == project.CurrentVersionNumber,
            cancellationToken);
        if (!currentVersion.IsLocked)
        {
            currentVersion.IsLocked = true;
            currentVersion.LockedAtUtc = DateTimeOffset.UtcNow;
        }

        project.Status = ProjectStatuses.Submitted;
        project.SubmittedAtUtc = DateTimeOffset.UtcNow;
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
                currentVersion.FundingTargetMinor,
                currentVersion.FundingTargetCurrency
            }),
            IpAddress: ipAddress), cancellationToken);

        await transaction.CommitAsync(cancellationToken);
        return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
    }

    public async Task<ProjectOperationResult> AssignReceivingOrganizationAsync(
        Guid projectId, Guid organizationId, string actorSubject, string correlationId, string? ipAddress,
        CancellationToken cancellationToken = default)
    {
        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);
        var project = await dbContext.Projects
            .FromSqlInterpolated($"SELECT * FROM moon.projects WHERE \"Id\" = {projectId} FOR UPDATE")
            .SingleOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return ProjectOperationResult.Failure("project_not_found", "Project was not found.");
        }

        var actorIsActive = await dbContext.Users.AsNoTracking()
            .AnyAsync(x => x.ExternalSubject == actorSubject && x.IsActive, cancellationToken);
        if (!actorIsActive)
        {
            return ProjectOperationResult.Failure("project_assignment_actor_inactive", "The assigning user must be active.");
        }

        if (project.Status != ProjectStatuses.Approved && project.Status != ProjectStatuses.Published)
        {
            return ProjectOperationResult.Failure("project_assignment_invalid_state", "The receiving organization can be assigned only after the project is approved.");
        }

        var organization = await dbContext.Organizations.AsNoTracking()
            .SingleOrDefaultAsync(x => x.Id == organizationId && x.Status == "active"
                && (x.Type == "emdad" || x.Type == "supervisor"), cancellationToken);
        if (organization is null)
        {
            return ProjectOperationResult.Failure("project_receiving_organization_invalid", "Select an active registered receiving organization.");
        }

        if (await dbContext.FundingCommitments.AsNoTracking().AnyAsync(x => x.ProjectId == projectId, cancellationToken))
        {
            return ProjectOperationResult.Failure("project_organization_locked", "The receiving organization is locked after the first recorded participation.");
        }

        var previousOrganizationId = project.AssignedOrganizationId;
        if (previousOrganizationId == organizationId)
        {
            await transaction.CommitAsync(cancellationToken);
            return ProjectOperationResult.Success(await BuildViewAsync(project, cancellationToken));
        }

        project.AssignedOrganizationId = organizationId;
        await dbContext.SaveChangesAsync(cancellationToken);
        await auditWriter.AppendAsync(new AuditWriteRequest(
            actorSubject, "project.receiving_organization.assigned", "project", project.Id.ToString(),
            correlationId, organizationId.ToString(), project.Id.ToString(),
            BeforeJson: JsonSerializer.Serialize(new { AssignedOrganizationId = previousOrganizationId }),
            AfterJson: JsonSerializer.Serialize(new { project.AssignedOrganizationId, ReceivingOrganization = organization.Name }),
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
        if (project.AssignedOrganizationId is null)
        {
            return ProjectOperationResult.Failure("project_receiving_organization_required", "Assign a receiving organization before publishing the project.");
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

    private async Task<bool> HasActiveOrganizationAccessAsync(
        string actorSubject,
        Guid organizationId,
        CancellationToken cancellationToken)
    {
        return await (
            from membership in dbContext.Memberships.AsNoTracking()
            join user in dbContext.Users.AsNoTracking() on membership.UserId equals user.Id
            join organization in dbContext.Organizations.AsNoTracking() on membership.OrganizationId equals organization.Id
            where user.ExternalSubject == actorSubject
                  && user.IsActive
                  && membership.OrganizationId == organizationId
                  && membership.IsActive
                  && organization.Status == "active"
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
            x.LockedAtUtc)).ToList();

        var assignedOrganizationName = project.AssignedOrganizationId is Guid assignedOrganizationId
            ? await dbContext.Organizations.AsNoTracking().Where(x => x.Id == assignedOrganizationId).Select(x => x.Name).SingleOrDefaultAsync(cancellationToken)
            : null;

        return new ProjectView(
            project.Id,
            project.OrganizationId,
            project.AssignedOrganizationId,
            assignedOrganizationName,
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
}
