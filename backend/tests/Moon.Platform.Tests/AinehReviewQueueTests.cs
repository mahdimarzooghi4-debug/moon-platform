using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Moon.Platform.Api.Modules.StartupRegistration;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehReviewQueueTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);
    public async Task InitializeAsync() { await using var db=Db(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db=Db(); await TestPostgresDatabase.DeleteAsync(db); }
    [Fact]
    public async Task QueueUsesLockedSubmittedVersionAndDeniesOtherRoles()
    {
        await using var db=Db();
        var house=new Organization {Name="House",Type="creative_house"};
        var owner=new Organization {Name="Startup",Type="startup"};
        var user=new AppUser {ExternalSubject="fixture-aineh"};
        var membership=new Membership {UserId=user.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId};
        var project=new Project {OrganizationId=owner.Id,Status=ProjectStatuses.Submitted,SubmittedAtUtc=DateTimeOffset.UtcNow,CurrentVersionNumber=2,CreatedBySubject="fixture"};
        var draft=new Project {OrganizationId=owner.Id,CreatedBySubject="fixture"};
        var locked=new ProjectVersion {ProjectId=project.Id,VersionNumber=2,Title="Current dossier",Description="fixture",IsLocked=true,LockedAtUtc=DateTimeOffset.UtcNow,CreatedBySubject="fixture"};
        db.Organizations.AddRange(house,owner); db.Users.Add(user); db.Memberships.Add(membership); db.Projects.AddRange(project,draft);
        db.ProjectVersions.AddRange(locked,new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Old dossier",CreatedBySubject="fixture"},new ProjectVersion {ProjectId=draft.Id,Title="Draft dossier",VersionNumber=1,CreatedBySubject="fixture"});
        await db.SaveChangesAsync();
        async Task<IResult> Read(string? q=null,Guid? id=null,string role=SystemRoles.ProductOwner,int page=1)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",user.ExternalSubject),new Claim("roles",role)},"fixture"));
            return await AinehProjectReviewQueueEndpoints.ListAsync(page,q,id,principal,new DefaultHttpContext(),db,CancellationToken.None);
        }
        db.StartupApplications.AddRange(
            new StartupApplication { TrackingCode="fixture-1",Name="Fixture",ContactName="Fixture",Mobile="09000000000",Email="fixture@example.invalid",Description="fixture" },
            new StartupApplication { TrackingCode="fixture-2",Name="Fixture 2",ContactName="Fixture",Mobile="09000000001",Email="fixture@example.invalid",Description="fixture",Status="pending_activation" });
        await db.SaveChangesAsync();
        async Task<IResult> Dashboard(string role=SystemRoles.ProductOwner)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",user.ExternalSubject),new Claim("roles",role)},"fixture"));
            var http=new DefaultHttpContext();
            var result=await AinehDashboardEndpoints.ReadAsync(principal,http,db,CancellationToken.None);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            return result;
        }
        var snapshot=Assert.IsType<AinehDashboardSnapshot>(((IValueHttpResult)await Dashboard()).Value);
        Assert.Equal(1,snapshot.ActiveRegisteredStartups);
        Assert.Equal(1,snapshot.PendingStartupApplications);
        Assert.Equal(1,snapshot.PendingStartupActivations);
        Assert.Equal(1,snapshot.SubmittedProjectReviewQueue);
        Assert.Equal(0,snapshot.PublishedProjects);
        Assert.Equal("full", snapshot.AccessScope);
        // Existing startup-application read access is sufficient only for its own counts.
        var limited=Assert.IsType<AinehDashboardSnapshot>(((IValueHttpResult)await Dashboard(SystemRoles.Evaluator)).Value);
        Assert.Equal("applications_only",limited.AccessScope);
        Assert.Equal(1,limited.PendingStartupApplications);
        Assert.Equal(1,limited.PendingStartupActivations);
        Assert.Null(limited.ActiveRegisteredStartups);
        Assert.Null(limited.SubmittedProjectReviewQueue);
        Assert.Null(limited.PublishedProjects);
        var evaluator=new AppUser { ExternalSubject="fixture-evaluator" };
        var evaluatorMembership=new Membership {UserId=evaluator.Id,OrganizationId=house.Id,RoleId=SystemRoles.EvaluatorId};
        db.Users.Add(evaluator);db.Memberships.Add(evaluatorMembership);await db.SaveChangesAsync();
        async Task<IResult> EvaluatorDashboard(string subject,string role)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",subject),new Claim("roles",role)},"fixture"));
            return await AinehDashboardEndpoints.ReadAsync(principal,new DefaultHttpContext(),db,CancellationToken.None);
        }
        // Even a product-owner token cannot turn an evaluator membership into full access.
        var evaluatorView=Assert.IsType<AinehDashboardSnapshot>(((IValueHttpResult)await EvaluatorDashboard(evaluator.ExternalSubject,SystemRoles.ProductOwner)).Value);
        Assert.Equal("applications_only",evaluatorView.AccessScope);
        Assert.Null(evaluatorView.SubmittedProjectReviewQueue);
        Assert.Null(evaluatorView.PublishedProjects);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await EvaluatorDashboard("unregistered",SystemRoles.ProductOwner));
        evaluatorMembership.IsActive=false;await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await EvaluatorDashboard(evaluator.ExternalSubject,SystemRoles.Evaluator));
        var view=Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read()).Value);
        Assert.Equal(1,view.Total); Assert.Equal(locked.Id,Assert.Single(view.Items).VersionId);
        Assert.Equal(0,Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read("Old")).Value).Total);
        Assert.Equal(1,Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read("Startup",project.Id)).Value).Total);
        Assert.Empty(Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read(page:2)).Value).Items);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(role:SystemRoles.SystemAdmin));
        async Task<IResult> History(string role=SystemRoles.ProductOwner,string? category=null,string? decision=null)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",user.ExternalSubject),new Claim("roles",role)},"fixture"));
            return await AinehEvaluationHistoryEndpoints.ListAsync(1,principal,new DefaultHttpContext(),db,CancellationToken.None,category,decision);
        }
        Assert.Empty(Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History()).Value).Items);
        db.AuditEvents.AddRange(
            new Moon.Platform.Api.Common.Auditing.AuditEvent { Action="project.initial_approval",SubjectType="project",SubjectId=project.Id.ToString(),ProjectId=project.Id.ToString(),OrganizationId=owner.Id.ToString(),ActorSubject="fixture",CorrelationId=Guid.NewGuid().ToString() },
            new Moon.Platform.Api.Common.Auditing.AuditEvent { Action="project.publication_requested",SubjectType="project",SubjectId=project.Id.ToString(),ProjectId=project.Id.ToString(),OrganizationId=owner.Id.ToString(),ActorSubject="fixture",CorrelationId=Guid.NewGuid().ToString() });
        await db.SaveChangesAsync();
        var history=Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History()).Value);
        Assert.Equal("APPROVE",Assert.Single(history.Items).Decision);
        Assert.Equal(project.Id,Assert.Single(history.Items).ProjectId);
        Assert.Null(Assert.Single(history.Items).ReviewedVersionNumber);
        Assert.Empty(Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History(category:"FINAL")).Value).Items);
        Assert.Empty(Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History(decision:"REJECT")).Value).Items);
        var identity=new Moon.Platform.Api.Modules.Execution.ReportIdentity(project.Id,locked.Id,new string('a',64),1);
        var reportId=Guid.NewGuid();
        var submission=new Moon.Platform.Api.Modules.Execution.ApprovedReportEvent(Guid.NewGuid(),identity,1,null,"SUBMITTED",reportId,new string('b',64),"fixture","fixture-proof");
        var rejection=new Moon.Platform.Api.Modules.Execution.ApprovedReportEvent(Guid.NewGuid(),identity,2,submission.EventId,"REJECTED",reportId,new string('b',64),"fixture","fixture-proof","fixture reason");
        foreach(var entry in new[]{submission,rejection})
            db.AuditEvents.Add(new Moon.Platform.Api.Common.Auditing.AuditEvent { Action="execution.report.recorded",SubjectType="approved_report",SubjectId=project.Id.ToString()+":1",ProjectId=project.Id.ToString(),OrganizationId=owner.Id.ToString(),ActorSubject="fixture",CorrelationId=Guid.NewGuid().ToString(),AfterJson=System.Text.Json.JsonSerializer.Serialize(entry) });
        await db.SaveChangesAsync();
        var stageHistory=Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History(category:"STAGE",decision:"REJECT")).Value);
        var stageRow=Assert.Single(stageHistory.Items);
        Assert.Equal("STAGE",stageRow.Category);
        Assert.Equal(1,stageRow.StageSequence);
        Assert.Equal(2,stageRow.Revision);
        Assert.Equal(2,stageRow.ReviewedVersionNumber);
        Assert.Equal("Current dossier",stageRow.ReviewedTitle);
        Assert.Equal(2,Assert.IsType<AinehEvaluationHistoryPage>(((IValueHttpResult)await History()).Value).Items.Count);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await History(SystemRoles.Evaluator));
        async Task<AinehProjectAccess> Access(string role)
        {
            var principal=new ClaimsPrincipal(new ClaimsIdentity(new[]{new Claim("sub",user.ExternalSubject),new Claim("roles",role)},"fixture","name","roles"));
            var result=await AinehProjectAccessEndpoints.ReadAsync(principal,new DefaultHttpContext(),db,CancellationToken.None);
            return Assert.IsType<AinehProjectAccess>(((IValueHttpResult)result).Value);
        }
        Assert.True((await Access(SystemRoles.ProductOwner)).CanReadProjectWorkspaces);
        Assert.False((await Access(SystemRoles.Evaluator)).CanReadProjectWorkspaces);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await History(SystemRoles.SystemAdmin));
        membership.IsActive=false; await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Dashboard());
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read());
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await History());
        Assert.False((await Access(SystemRoles.ProductOwner)).ActiveAinehProductOwnerMembership);
    }
}
