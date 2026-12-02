using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class Phase1ProjectTests : IAsyncLifetime
{
    private readonly string _connectionString = TestPostgresDatabase.CreateConnectionString();

    public async Task InitializeAsync()
    {
        await using var db = CreateDbContext();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db = CreateDbContext();
        await TestPostgresDatabase.DeleteAsync(db);
    }

    [Fact]
    public async Task Project_versions_lock_and_submit_is_non_bypassable()
    {
        await using var db = CreateDbContext();
        var writer = new AuditWriter(db);
        var service = new ProjectService(db, writer);

        var organization = new Organization
        {
            Name = "Project Owner Organization",
            Type = "startup"
        };
        var user = new AppUser
        {
            ExternalSubject = "project-owner-subject",
            DisplayName = "Project Owner"
        };
        db.Organizations.Add(organization);
        db.Users.Add(user);
        db.Memberships.Add(new Membership
        {
            UserId = user.Id,
            OrganizationId = organization.Id,
            RoleId = SystemRoles.StartupId
        });
        await db.SaveChangesAsync();

        var created = await service.CreateAsync(
            organization.Id,
            "نسخه اول پروژه",
            "شرح نسخه اول",
            user.ExternalSubject,
            "project-create",
            "127.0.0.1");

        Assert.True(created.Succeeded);
        Assert.NotNull(created.Project);
        Assert.Equal(ProjectStatuses.Draft, created.Project!.Status);
        Assert.Equal(1, created.Project.CurrentVersionNumber);
        var firstVersion = Assert.Single(created.Project.Versions);
        Assert.False(firstVersion.IsLocked);

        var versioned = await service.AddVersionAsync(
            created.Project.ProjectId,
            "نسخه دوم پروژه",
            "شرح نسخه دوم",
            user.ExternalSubject,
            "project-version",
            "127.0.0.1");

        Assert.True(versioned.Succeeded);
        Assert.NotNull(versioned.Project);
        Assert.Equal(2, versioned.Project!.CurrentVersionNumber);
        Assert.Equal(2, versioned.Project.Versions.Count);
        Assert.True(versioned.Project.Versions.Single(x => x.VersionNumber == 1).IsLocked);
        Assert.False(versioned.Project.Versions.Single(x => x.VersionNumber == 2).IsLocked);

        var submitted = await service.SubmitAsync(
            created.Project.ProjectId,
            user.ExternalSubject,
            "project-submit",
            "127.0.0.1");

        Assert.True(submitted.Succeeded);
        Assert.NotNull(submitted.Project);
        Assert.Equal(ProjectStatuses.Submitted, submitted.Project!.Status);
        Assert.NotNull(submitted.Project.SubmittedAtUtc);
        Assert.True(submitted.Project.Versions.Single(x => x.VersionNumber == 2).IsLocked);

        var afterSubmitVersionAttempt = await service.AddVersionAsync(
            created.Project.ProjectId,
            "نسخه غیرمجاز",
            "نباید ثبت شود",
            user.ExternalSubject,
            "project-version-after-submit",
            "127.0.0.1");
        Assert.False(afterSubmitVersionAttempt.Succeeded);
        Assert.Equal("project_version_locked", afterSubmitVersionAttempt.ErrorCode);

        var afterSubmitAgain = await service.SubmitAsync(
            created.Project.ProjectId,
            user.ExternalSubject,
            "project-submit-again",
            "127.0.0.1");
        Assert.False(afterSubmitAgain.Succeeded);
        Assert.Equal("project_invalid_state", afterSubmitAgain.ErrorCode);

        var storedVersion = await db.ProjectVersions.SingleAsync(
            x => x.ProjectId == created.Project.ProjectId && x.VersionNumber == 2);
        storedVersion.IsLocked = false;
        await Assert.ThrowsAsync<InvalidOperationException>(() => db.SaveChangesAsync());

        var actions = await db.AuditEvents
            .Where(x => x.ProjectId == created.Project.ProjectId.ToString())
            .Select(x => x.Action)
            .ToListAsync();
        Assert.Contains("project.created", actions);
        Assert.Contains("project.version.created", actions);
        Assert.Contains("project.submitted", actions);
    }

    [Fact]
    public async Task Project_creation_requires_active_organization_membership()
    {
        await using var db = CreateDbContext();
        var service = new ProjectService(db, new AuditWriter(db));
        var organization = new Organization
        {
            Name = "Restricted Organization",
            Type = "startup"
        };
        db.Organizations.Add(organization);
        await db.SaveChangesAsync();

        var result = await service.CreateAsync(
            organization.Id,
            "Unauthorized Project",
            "No membership",
            "unknown-subject",
            "project-forbidden",
            "127.0.0.1");

        Assert.False(result.Succeeded);
        Assert.Equal("project_access_denied", result.ErrorCode);
        Assert.Empty(await db.Projects.ToListAsync());
        Assert.Empty(await db.ProjectVersions.ToListAsync());
    }

    [Fact]
    public async Task ProjectAccessRequiresCanonicalStartupRoleAndStartupOrganization()
    {
        await using var db = CreateDbContext();
        var service = new ProjectService(db, new AuditWriter(db));
        var startup = new Organization {Name="Startup",Type="startup"};
        var company = new Organization {Name="Company",Type="company"};
        var owner = new AppUser {ExternalSubject="canonical-owner"};
        var outsider = new AppUser {ExternalSubject="legacy-incompatible"};
        db.Organizations.AddRange(startup,company);
        db.Users.AddRange(owner,outsider);
        db.Memberships.AddRange(
            new Membership {UserId=owner.Id,OrganizationId=startup.Id,RoleId=SystemRoles.StartupId},
            new Membership {UserId=outsider.Id,OrganizationId=startup.Id,RoleId=SystemRoles.SupervisorId},
            new Membership {UserId=outsider.Id,OrganizationId=company.Id,RoleId=SystemRoles.CompanyId});
        await db.SaveChangesAsync();
        Assert.False((await service.CreateAsync(company.Id,"Denied","Denied",outsider.ExternalSubject,"company-denied",null)).Succeeded);
        Assert.False((await service.CreateAsync(startup.Id,"Denied","Denied",outsider.ExternalSubject,"role-denied",null)).Succeeded);
        var created=await service.CreateAsync(startup.Id,"Owned","Draft",owner.ExternalSubject,"owner",null);
        Assert.True(created.Succeeded);
        var project=created.Project!.ProjectId;
        Assert.False((await service.GetAsync(project,outsider.ExternalSubject)).Succeeded);
        Assert.False((await service.AddVersionAsync(project,"Denied","Denied",outsider.ExternalSubject,"version-denied",null)).Succeeded);
        Assert.False((await service.SubmitAsync(project,outsider.ExternalSubject,"submit-denied",null)).Succeeded);
        await Assert.ThrowsAsync<UnauthorizedAccessException>(()=>service.ListForOrganizationAsync(startup.Id,outsider.ExternalSubject));
        Assert.Single(await service.ListForOrganizationAsync(startup.Id,owner.ExternalSubject));
        Assert.Equal(ProjectStatuses.Draft,(await db.Projects.AsNoTracking().SingleAsync()).Status);
    }

    [Fact]
    public async Task CompletePlanSubmissionRejectsMissingAndStaleVersionsWithoutLockingDraft()
    {
        await using var db = CreateDbContext();
        var service=new ProjectService(db,new AuditWriter(db));
        var startup=new Organization {Name="Complete plan fixture",Type="startup"};
        var user=new AppUser {ExternalSubject="complete-plan-owner"};
        db.Organizations.Add(startup);db.Users.Add(user);
        db.Memberships.Add(new Membership {UserId=user.Id,OrganizationId=startup.Id,RoleId=SystemRoles.StartupId});
        await db.SaveChangesAsync();
        var draft=await service.CreateAsync(startup.Id,"Draft","Fixture",1000,"IRR",user.ExternalSubject,"create",null);
        var project=draft.Project!;
        var original=Assert.Single(project.Versions);
        var denied=await service.SubmitCompletePlanAsync(project.ProjectId,original.VersionId,user.ExternalSubject,"incomplete",null);
        Assert.Equal("project_plan_incomplete",denied.ErrorCode);
        Assert.False((await db.ProjectVersions.AsNoTracking().SingleAsync()).IsLocked);
        Assert.Equal(ProjectStatuses.Draft,(await db.Projects.AsNoTracking().SingleAsync()).Status);
        var plan=new {planSchemaVersion=1,steps=new Dictionary<string,Dictionary<string,string[]>>
        {
            ["1"]=new() {["عنوان پروژه"]=["Fixture"],["مسئله مشخص"]=["Problem"],["جامعه هدف"]=["Group"]},
            ["2"]=new() {["راهکار اجرایی"]=["Plan"],["عنوان فاز"]=["Phase"],["تاریخ شروع"]=["Start"],["تاریخ پایان"]=["End"],
                ["خروجی قابل تحویل فاز"]=["Deliverable"],["شاخص فاز"]=["Indicator"],["هدف و واحد شاخص فاز"]=["One unit"],
                ["روش سنجش فاز"]=["Method"],["بودجه فاز (تومان)"]=["۱۰۰"],["پرداخت فاز (تومان)"]=["100"],
                ["زمان و شرایط پرداخت فاز"]=["Terms"]},
            ["3"]=new() {["بودجه کل پروژه (تومان)"]=["۱۰۰"],["شرایط پیش‌پرداخت پروژه"]=["ندارد"]}
        }};
        var json=System.Text.Json.JsonSerializer.Serialize(plan);
        var saved=await service.AddVersionAsync(project.ProjectId,"Complete","Fixture",1000,"IRR",user.ExternalSubject,"save",null,proposalDataJson:json);
        var current=saved.Project!.Versions.Single(x=>x.VersionNumber==saved.Project.CurrentVersionNumber);
        Assert.Equal("project_version_changed",(await service.SubmitCompletePlanAsync(project.ProjectId,original.VersionId,user.ExternalSubject,"stale",null)).ErrorCode);
        Assert.Equal("project_plan_incomplete",(await service.SubmitCompletePlanAsync(project.ProjectId,current.VersionId,user.ExternalSubject,"legacy",null)).ErrorCode);
        Assert.False((await db.ProjectVersions.AsNoTracking().SingleAsync(x=>x.Id==current.VersionId)).IsLocked);
        Assert.Equal(ProjectStatuses.Draft,(await db.Projects.AsNoTracking().SingleAsync()).Status);
        Assert.False(await db.AuditEvents.AnyAsync(x=>x.Action=="project.submitted"));
        var oldVersion=current.VersionId;
        var missingEvidence=System.Text.Json.JsonSerializer.Serialize(new {planSchemaVersion=2,plan.steps});
        var incomplete=await service.AddVersionAsync(project.ProjectId,"Incomplete v2","Fixture",1000,"IRR",user.ExternalSubject,"save-incomplete-v2",null,proposalDataJson:missingEvidence);
        current=incomplete.Project!.Versions.Single(x=>x.VersionNumber==incomplete.Project.CurrentVersionNumber);
        Assert.Equal("project_plan_incomplete",(await service.SubmitCompletePlanAsync(project.ProjectId,current.VersionId,user.ExternalSubject,"missing-evidence",null)).ErrorCode);
        Assert.False((await db.ProjectVersions.AsNoTracking().SingleAsync(x=>x.Id==current.VersionId)).IsLocked);
        Assert.False(await db.AuditEvents.AnyAsync(x=>x.Action=="project.submitted"));
        plan.steps["2"][CompleteProjectPlan.StageEvidenceField]=["Required proof"];
        var valid=await service.AddVersionAsync(project.ProjectId,"Complete v2","Fixture",1000,"IRR",user.ExternalSubject,"save-v2",null,
            proposalDataJson:System.Text.Json.JsonSerializer.Serialize(new {planSchemaVersion=2,plan.steps}));
        current=valid.Project!.Versions.Single(x=>x.VersionNumber==valid.Project.CurrentVersionNumber);
        var preserved=await db.ProjectVersions.AsNoTracking().SingleAsync(x=>x.Id==oldVersion);
        Assert.True(CompleteProjectPlan.BuildReview(preserved).StructurallyComplete);
        Assert.False(CompleteProjectPlan.BuildReview(preserved).StageEvidenceRequirementsComplete);
        var submitted=await service.SubmitCompletePlanAsync(project.ProjectId,current.VersionId,user.ExternalSubject,"submit",null);
        Assert.True(submitted.Succeeded);
        Assert.Equal(ProjectStatuses.Submitted,submitted.Project!.Status);
        Assert.True(submitted.Project.Versions.Single(x=>x.VersionId==current.VersionId).IsLocked);
        var audit=Assert.Single(await db.AuditEvents.Where(x=>x.Action=="project.submitted").ToListAsync());
        using var payload=System.Text.Json.JsonDocument.Parse(audit.AfterJson!);
        var stored=await db.ProjectVersions.AsNoTracking().SingleAsync(x=>x.Id==current.VersionId);
        Assert.Equal(ProjectPlanFingerprint.Compute(stored),payload.RootElement.GetProperty("PlanDigest").GetString());
        Assert.Null(ProjectSubmissionEvidence.Blocker([audit],project.ProjectId,startup.Id,CompleteProjectPlan.BuildReview(stored)));
    }

    private MoonDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<MoonDbContext>()
            .UseNpgsql(_connectionString)
            .Options;

        return new MoonDbContext(options);
    }
}
