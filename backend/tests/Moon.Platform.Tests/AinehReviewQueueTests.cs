using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehReviewQueueTests : IAsyncLifetime
{
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("TEST_POSTGRES") ??
            "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only").Options);
    public async Task InitializeAsync() { await using var db=Db(); await db.Database.EnsureDeletedAsync(); await db.Database.MigrateAsync(); }
    public async Task DisposeAsync() { await using var db=Db(); await db.Database.EnsureDeletedAsync(); }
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
        var view=Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read()).Value);
        Assert.Equal(1,view.Total); Assert.Equal(locked.Id,Assert.Single(view.Items).VersionId);
        Assert.Equal(0,Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read("Old")).Value).Total);
        Assert.Equal(1,Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read("Startup",project.Id)).Value).Total);
        Assert.Empty(Assert.IsType<AinehReviewPage>(((IValueHttpResult)await Read(page:2)).Value).Items);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(role:SystemRoles.SystemAdmin));
        membership.IsActive=false; await db.SaveChangesAsync();
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read());
    }
}
