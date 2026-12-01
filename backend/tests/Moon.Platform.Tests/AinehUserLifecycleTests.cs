using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehUserLifecycleTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private static ClaimsPrincipal Caller(string subject,string role)=>new(new ClaimsIdentity(
        [new Claim("sub",subject),new Claim("roles",role)],"fixture"));
    private sealed class NeverHandler:HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken cancellationToken)
            =>throw new InvalidOperationException("No Keycloak request is expected without configured enrichment credentials.");
    }
    private static KeycloakAccountClient NoProvider()
        =>new(new HttpClient(new NeverHandler()),new ConfigurationBuilder().Build());

    [Fact]
    public async Task WorkspaceIncludesExactLegacyWorkersWithoutInventingNamesOrPhones()
    {
        await using var db=Db();
        var house=new Organization{Name="Aineh",Type="creative_house",Status="active"};
        var manager=new AppUser{ExternalSubject="legacy-inventory-manager",DisplayName="مدیر"};
        var legacy=new AppUser{ExternalSubject=Guid.NewGuid().ToString("D"),DisplayName="کاربر قدیمی"};
        db.Organizations.Add(house);db.Users.AddRange(manager,legacy);
        db.Memberships.AddRange(
            new Membership{UserId=manager.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseManagerId},
            new Membership{UserId=legacy.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseUserId});
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,manager);
        var actor=Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseManager);
        await using var reader=Db();
        var result=await InternalUserRequestEndpoints.AinehWorkspaceAsync("aineh",house.Id,1,actor,
            new DefaultHttpContext(),reader,NoProvider(),default);
        var page=Assert.IsType<AinehManagedUserPage>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        var row=Assert.Single(page.Items);
        Assert.Equal(legacy.Id,row.UserId);
        Assert.Equal("کاربر قدیمی",row.DisplayName);
        Assert.Null(row.FirstName);Assert.Null(row.LastName);Assert.Null(row.Mobile);
        Assert.Equal("active",row.State);Assert.True(row.CanDeactivate);
    }

    [Fact]
    public async Task DeactivationRevokesEveryActiveGrantAndIsIdempotentWithoutDisablingGlobalAccount()
    {
        Organization house;AppUser manager,worker,foreign;
        await using(var db=Db())
        {
            house=new Organization{Name="Aineh",Type="creative_house",Status="active"};
            manager=new AppUser{ExternalSubject="deactivation-manager",DisplayName="مدیر"};
            worker=new AppUser{ExternalSubject=Guid.NewGuid().ToString("D"),DisplayName="کاربر"};
            var foreignHouse=new Organization{Name="Other",Type="emdad",Status="active"};
            foreign=new AppUser{ExternalSubject=Guid.NewGuid().ToString("D"),DisplayName="کاربر دیگر"};
            db.Organizations.AddRange(house,foreignHouse);db.Users.AddRange(manager,worker,foreign);
            db.Memberships.AddRange(
                new Membership{UserId=manager.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseManagerId},
                new Membership{UserId=worker.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseUserId},
                new Membership{UserId=foreign.Id,OrganizationId=foreignHouse.Id,RoleId=SystemRoles.CreativeHouseUserId});
            await db.SaveChangesAsync();
            await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,manager);
        }
        var actor=Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseManager);
        var workerCaller=Caller(worker.ExternalSubject,AccountRoleContract.CreativeHouseUser);
        await using(var grantDb=Db())
        {
            var grant=await new ScopedCapabilityService(grantDb).SetAsync(actor,
                new("aineh",house.Id,worker.Id,"project.stop",true,0,Guid.NewGuid()));
            Assert.Equal("applied",grant.Code);
        }
        await using(var check=Db())
        {
            await using var tx=await check.Database.BeginTransactionAsync();
            Assert.True(await new ScopedCapabilityService(check).AuthorizeAinehAsync(workerCaller,"project.stop"));
            await tx.CommitAsync();
        }
        var command=new DeactivateAinehUser(Guid.NewGuid());
        async Task<IResult> Deactivate(Guid target)
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.DeactivateAinehUserAsync("aineh",house.Id,target,command,
                actor,new DefaultHttpContext(),writer,default);
        }
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Deactivate(manager.Id)).StatusCode);
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Deactivate(foreign.Id)).StatusCode);
        var applied=await Deactivate(worker.Id);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(applied).StatusCode);
        Guid membershipId;
        await using(var check=Db())
        {
            var user=await check.Users.SingleAsync(u=>u.Id==worker.Id);
            var member=await check.Memberships.SingleAsync(m=>m.UserId==worker.Id&&m.OrganizationId==house.Id);
            membershipId=member.Id;
            Assert.True(user.IsActive);
            Assert.False(member.IsActive);
            var events=await check.DelegatedCapabilityEvents.Where(e=>e.ScopeKey=="aineh"&&e.TargetUserId==worker.Id)
                .OrderBy(e=>e.Revision).ToListAsync();
            Assert.Equal(2,events.Count);
            Assert.Equal(DelegatedCapabilityHistory.Grant,events[0].Kind);
            Assert.Equal(DelegatedCapabilityHistory.Revoke,events[1].Kind);
            Assert.Equal(1,await check.AuditEvents.CountAsync(a=>a.Action=="identity.membership.deactivated"
                &&a.SubjectId==member.Id.ToString()));
        }
        var repeated=await Deactivate(worker.Id);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(repeated).StatusCode);
        await using(var check=Db())
        {
            Assert.Equal(2,await check.DelegatedCapabilityEvents.CountAsync(e=>e.ScopeKey=="aineh"&&e.TargetUserId==worker.Id));
            Assert.Equal(1,await check.AuditEvents.CountAsync(a=>a.Action=="identity.membership.deactivated"
                &&a.SubjectId==membershipId.ToString()));
        }
        await using(var restore=Db())
        {
            var member=await restore.Memberships.SingleAsync(m=>m.UserId==worker.Id&&m.OrganizationId==house.Id);
            member.IsActive=true;await restore.SaveChangesAsync();
        }
        await using(var check=Db())
        {
            await using var tx=await check.Database.BeginTransactionAsync();
            Assert.False(await new ScopedCapabilityService(check).AuthorizeAinehAsync(workerCaller,"project.stop"));
            await tx.CommitAsync();
        }
        await using(var grantDb=Db())
        {
            var regrant=await new ScopedCapabilityService(grantDb).SetAsync(actor,
                new("aineh",house.Id,worker.Id,"project.stop",true,2,Guid.NewGuid()));
            Assert.Equal("applied",regrant.Code);
        }
        await using(var check=Db())
        {
            await using var tx=await check.Database.BeginTransactionAsync();
            Assert.True(await new ScopedCapabilityService(check).AuthorizeAinehAsync(workerCaller,"project.stop"));
            await tx.CommitAsync();
        }
    }
}
