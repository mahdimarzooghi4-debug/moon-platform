using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectReceivingOrganizationFoundationTests : IAsyncLifetime
{
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(Environment.GetEnvironmentVariable("TEST_POSTGRES") ??
            "Host=localhost;Port=5432;Database=moon;Username=moon;Password=moon-local-only").Options);
    public async Task InitializeAsync()
    {
        await using var db=Db();
        await db.Database.EnsureDeletedAsync();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db=Db();
        await db.Database.EnsureDeletedAsync();
    }

    [Fact]
    public async Task FoundationHasNoBackfillAndEnforcesSingleImmutableRecipientAndExactProjectVersion()
    {
        await using var db=Db();
        var owner=new Organization {Name="Owner",Type="startup"};
        var first=new Organization {Name="First",Type="supervisor"};
        var second=new Organization {Name="Second",Type="emdad"};
        var project=new Project {OrganizationId=owner.Id,CreatedBySubject="fixture"};
        var other=new Project {OrganizationId=owner.Id,CreatedBySubject="fixture",CurrentVersionNumber=2};
        db.Organizations.AddRange(owner,first,second);
        db.Projects.AddRange(project,other);
        db.ProjectVersions.AddRange(new ProjectVersion {ProjectId=project.Id,VersionNumber=1,Title="Fixture",CreatedBySubject="fixture"},
            new ProjectVersion {ProjectId=other.Id,VersionNumber=2,Title="Other",CreatedBySubject="fixture"});
        await db.SaveChangesAsync();
        Assert.Empty(await db.ProjectReceivingOrganizations.ToListAsync());
        ProjectReceivingOrganization Row(Guid pid,Guid org,int version)=>new()
        {
            ProjectId=pid,RegisteredOrganizationId=org,ReviewedVersionNumber=version,SelectedBySubject="fixture-aineh",
            CorrelationId="fixture-review",SelectedAtUtc=DateTimeOffset.UtcNow
        };
        async Task Reject(ProjectReceivingOrganization row)
        {
            await using var writer=Db();
            writer.ProjectReceivingOrganizations.Add(row);
            await Assert.ThrowsAsync<DbUpdateException>(()=>writer.SaveChangesAsync());
        }
        await Reject(Row(project.Id,first.Id,2)); // version belongs to another project
        await Reject(Row(project.Id,Guid.NewGuid(),1));
        await Reject(Row(project.Id,owner.Id,1));
        async Task<bool> Insert(Guid org)
        {
            await using var writer=Db();
            writer.ProjectReceivingOrganizations.Add(Row(project.Id,org,1));
            try { await writer.SaveChangesAsync(); return true; }
            catch(DbUpdateException e) when(e.InnerException is Npgsql.PostgresException {SqlState:"23505"}) {return false;}
        }
        var outcomes=await Task.WhenAll(Insert(first.Id),Insert(second.Id));
        Assert.Single(outcomes,x=>x);
        var stored=await db.ProjectReceivingOrganizations.AsNoTracking().SingleAsync();
        Assert.Equal(project.Id,stored.ProjectId);
        Assert.Equal(1,stored.ReviewedVersionNumber);
        Assert.Equal(owner.Id,(await db.Projects.AsNoTracking().SingleAsync(x=>x.Id==project.Id)).OrganizationId);
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.project_receiving_organizations SET \"RegisteredOrganizationId\" = {first.Id} WHERE \"ProjectId\" = {project.Id}"));
        await Assert.ThrowsAsync<Npgsql.PostgresException>(()=>db.Database.ExecuteSqlInterpolatedAsync(
            $"DELETE FROM moon.project_receiving_organizations WHERE \"ProjectId\" = {project.Id}"));
        Assert.Equal(stored.AssociationId,(await db.ProjectReceivingOrganizations.AsNoTracking().SingleAsync()).AssociationId);
    }
}
