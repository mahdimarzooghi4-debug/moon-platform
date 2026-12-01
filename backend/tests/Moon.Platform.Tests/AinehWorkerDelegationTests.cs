using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehWorkerDelegationTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private static ClaimsPrincipal Caller(AppUser u,params string[] roles)=>new(new ClaimsIdentity(
        new[]{new Claim("sub",u.ExternalSubject)}.Concat(roles.Select(r=>new Claim("roles",r))),"fixture"));
    [Fact]
    public async Task ExactWorkerCanUseOnlyExplicitGrantAndNeverManageAccounts()
    {
        await using var db=Db();
        var house=new Organization{Name="Aineh",Type="creative_house",Status="active"};
        var other=new Organization{Name="Other",Type="emdad",Status="active"};
        var manager=new AppUser{ExternalSubject="aineh-manager"};
        var worker=new AppUser{ExternalSubject="aineh-worker",DisplayName="Fixture worker"};
        var foreign=new AppUser{ExternalSubject="foreign-worker"};
        var mixed=new AppUser{ExternalSubject="mixed-worker"};
        db.Organizations.AddRange(house,other);db.Users.AddRange(manager,worker,foreign,mixed);
        var membership=new Membership{UserId=worker.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseUserId};
        db.Memberships.AddRange(
            new Membership{UserId=manager.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseManagerId},
            membership,
            new Membership{UserId=foreign.Id,OrganizationId=other.Id,RoleId=SystemRoles.CreativeHouseUserId},
            new Membership{UserId=mixed.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseUserId},
            new Membership{UserId=mixed.Id,OrganizationId=other.Id,RoleId=SystemRoles.SupervisorId});
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,manager);
        var principal=Caller(manager,AccountRoleContract.CreativeHouseManager);
        var actor=Caller(worker,AccountRoleContract.CreativeHouseUser);
        async Task<string> Check(ClaimsPrincipal caller,string op)
        {
            await using var reader=Db();await using var tx=await reader.Database.BeginTransactionAsync();
            return (await new ScopedCapabilityService(reader).AuthorizeAsync(caller,"aineh",house.Id,op)).Code;
        }
        async Task<string> Change(Guid target,bool grant,int rev,ClaimsPrincipal caller)
        {
            await using var writer=Db();
            return (await new ScopedCapabilityService(writer).SetAsync(caller,
                new("aineh",house.Id,target,"project.stop",grant,rev,Guid.NewGuid()))).Code;
        }
        async Task<(bool Review,bool Followup,bool Applications,bool General)> Read()
        {
            await using var reader=Db();
            await using var tx=await reader.Database.BeginTransactionAsync();
            return (await AinehWorkspaceAdmission.CanReadProjectReviewAsync(reader,actor,default),
                await AinehWorkspaceAdmission.CanReadProjectFollowupAsync(reader,actor,default),
                await AinehWorkspaceAdmission.CanReadApplicationsAsync(reader,actor,default),
                await AinehWorkspaceAdmission.CanReadProjectsAsync(reader,actor,default));
        }
        Assert.Equal((false,false,false,false),await Read());
        Assert.Equal("delegation_required",await Check(actor,"project.stop"));
        Assert.Equal("authority_required",await Check(actor,PrincipalCapabilityBoundary.ManageSubordinateAccess));
        Assert.Equal("authority_required",await Change(worker.Id,true,0,actor));
        Assert.Equal("target_not_eligible",await Change(foreign.Id,true,0,principal));
        Assert.Equal("target_not_eligible",await Change(mixed.Id,true,0,principal));
        Assert.Equal("target_not_eligible",await Change(manager.Id,true,0,principal));
        await using(var reader=Db())
        {
            var list=await PanelDelegationEndpoints.ListAsync("aineh",null,1,principal,new DefaultHttpContext(),reader,default);
            var page=Assert.IsType<PanelDelegationPage>(Assert.IsAssignableFrom<IValueHttpResult>(list).Value);
            Assert.Contains(page.Items,x=>x.UserId==worker.Id);
            Assert.DoesNotContain(page.Items,x=>x.UserId==foreign.Id||x.UserId==mixed.Id||x.UserId==manager.Id);
        }
        Assert.Equal("applied",await Change(worker.Id,true,0,principal));
        Assert.Equal("allowed",await Check(actor,"project.stop"));
        Assert.Equal((false,true,false,false),await Read());
        await using(var writer=Db())
        {
            Assert.Equal("applied",(await new ScopedCapabilityService(writer).SetAsync(principal,
                new("aineh",house.Id,worker.Id,"project.reject",true,0,Guid.NewGuid()))).Code);
        }
        Assert.Equal((true,true,false,false),await Read());
        Assert.Equal("allowed",await Check(actor,"project.reject"));
        Assert.Equal("delegation_required",await Check(actor,"project.approve_assign"));
        Assert.Equal("authority_required",await Check(Caller(worker,AccountRoleContract.CreativeHouseUser,SystemRoles.ProductOwner),"project.stop"));
        Assert.Equal("role_reconciliation_required",await Check(Caller(worker,SystemRoles.ProductOwner),"project.stop"));
        Assert.Equal("scope_membership_required",await Check(Caller(foreign,AccountRoleContract.CreativeHouseUser),"project.stop"));
        Assert.Equal("scope_membership_required",await Check(Caller(mixed,AccountRoleContract.CreativeHouseUser),"project.stop"));
        Assert.Equal("applied",await Change(worker.Id,false,1,principal));
        Assert.Equal("delegation_required",await Check(actor,"project.stop"));
        Assert.Equal("applied",await Change(worker.Id,true,2,principal));
        await db.Database.ExecuteSqlInterpolatedAsync(
            $"UPDATE moon.memberships SET \"IsActive\"=false WHERE \"Id\"={membership.Id}");
        Assert.False(await Check(actor,"project.stop")=="allowed");
        Assert.Equal((false,false,false,false),await Read());
        Assert.Equal(4,await db.DelegatedCapabilityEvents.CountAsync());
    }
}
