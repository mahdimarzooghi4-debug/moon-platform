using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.AdminManagement;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AdminDashboardTests : IAsyncLifetime
{
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("TEST_POSTGRES") ??
            "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only")
        .AddInterceptors(new LedgerIntegrityInterceptor()).Options);
    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db = Db();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task DashboardReadsRegisteredCountsWithoutInventingFinancialOrLifecycleFacts()
    {
        await using var db = Db();
        var startup = new Organization { Name="Fixture startup", Type="startup", Status="active" };
        db.Organizations.AddRange(startup,
            new Organization { Name="Fixture company", Type="company", Status="inactive" },
            new Organization { Name="Fixture org", Type="supervisor", Status="active" },
            new Organization { Name="Fixture house", Type="creative_house", Status="active" });
        db.CompanyApplications.Add(CompanyApprovalTests.Application());
        db.AuditEvents.AddRange(new AuditEvent { Action="identity.organization.created", ActorSubject="private-fixture", SubjectType="organization", SubjectId="fixture", CorrelationId="fixture" },
            new AuditEvent { Action="company_application.detail_read", ActorSubject="private-fixture", SubjectType="company_application", SubjectId="fixture", CorrelationId="fixture" });
        await db.SaveChangesAsync();
        var admin = new CurrentIdentity(Guid.NewGuid(),"fixture-admin",null,true,[SystemRoles.SystemAdmin],[]);
        async Task<IResult> Read(CurrentIdentity actor, bool reviewEnabled)
        {
            var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
            { ["CompanyRegistration:ReviewEnabled"] = reviewEnabled ? "true" : "false" }).Build();
            return await AdminDashboardEndpoints.ReadAsync(new ClaimsPrincipal(),new DefaultHttpContext(),
                new FixedIdentity(actor),config,db,CancellationToken.None);
        }
        var result = Assert.IsType<AdminDashboardSnapshot>(((IValueHttpResult)await Read(admin,true)).Value);
        Assert.Equal(1,result.ActiveRegisteredOrganizations);
        Assert.Equal(0,result.ActiveRegisteredCompanies);
        Assert.Equal(1,result.ActiveRegisteredStartups);
        Assert.Equal(0,result.PublishedProjects);
        Assert.Equal(1,result.PendingCompanyApplications);
        Assert.Equal(0,result.PendingCompanyActivations);
        Assert.Equal("identity.organization.created",Assert.Single(result.RecentActivity).Action);
        var disabled = Assert.IsType<AdminDashboardSnapshot>(((IValueHttpResult)await Read(admin,false)).Value);
        Assert.Null(disabled.PendingCompanyApplications);
        Assert.Null(disabled.PendingCompanyActivations);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(admin with { IsActive=false },true));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(admin with { IdentityRoles=[SystemRoles.Company] },true));
    }
    [Fact]
    public async Task ProjectOversightUsesRealCurrentVersionAndRejectsLegacyMutation()
    {
        await using var db=Db();
        var startup=new Organization {Name="Actual startup",Type="startup"};
        var project=new Project {OrganizationId=startup.Id,CurrentVersionNumber=2,Status=ProjectStatuses.Submitted,CreatedBySubject="fixture"};
        db.Organizations.Add(startup);db.Projects.Add(project);
        db.ProjectVersions.AddRange(new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Old title",CreatedBySubject="fixture"},
            new ProjectVersion {ProjectId=project.Id,VersionNumber=2,Title="Actual title",FundingTargetMinor=9007199254740993L,FundingTargetCurrency="IRR",CreatedBySubject="fixture"});
        db.Set<AdminManagedProject>().Add(new AdminManagedProject {Id="legacy",Name="Shadow",Status="فعال",Stage="fake",FundingPercent=99});
        await db.SaveChangesAsync();
        var admin=new CurrentIdentity(Guid.NewGuid(),"fixture",null,true,[SystemRoles.SystemAdmin],[]);
        var http=new DefaultHttpContext();
        var result=await AdminProjectOversightEndpoints.ListAsync(1,"Actual",new ClaimsPrincipal(),http,new FixedIdentity(admin),db,CancellationToken.None);
        var view=Assert.IsType<AdminProjectOversightPage>(((IValueHttpResult)result).Value);
        var row=Assert.Single(view.Items);
        Assert.Equal("Actual title",row.Title);Assert.Equal("9007199254740993",row.FundingTargetMinor);
        Assert.Equal(project.Id,row.ProjectId);Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
        var old=await AdminProjectOversightEndpoints.DetailAsync("legacy",new ClaimsPrincipal(),http,new FixedIdentity(admin),db,CancellationToken.None);
        Assert.Equal(404,((IStatusCodeHttpResult)old).StatusCode);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await AdminProjectOversightEndpoints.ListAsync(1,null,new ClaimsPrincipal(),http,new FixedIdentity(admin with {IsActive=false}),db,CancellationToken.None));
        Assert.Equal(403,((IStatusCodeHttpResult)AdminProjectOversightEndpoints.RejectMutation(http)).StatusCode);
        Assert.Equal(1,await db.Set<AdminManagedProject>().CountAsync());
        Assert.Equal(ProjectStatuses.Submitted,(await db.Projects.AsNoTracking().SingleAsync()).Status);
    }

    private sealed class FixedIdentity(CurrentIdentity actor):IIdentitySyncService
    {
        public Task<CurrentIdentity?> GetCurrentAsync(ClaimsPrincipal principal,CancellationToken cancellationToken=default)=>Task.FromResult<CurrentIdentity?>(actor);
        public Task<CurrentIdentity> SyncAsync(ClaimsPrincipal principal,string correlationId,string? ipAddress,CancellationToken cancellationToken=default)=>Task.FromResult(actor);
    }
}
