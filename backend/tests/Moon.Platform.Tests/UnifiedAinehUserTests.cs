using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;
public sealed class UnifiedAinehUserTests:IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private static ClaimsPrincipal Caller(string subject,string role)=>new(new ClaimsIdentity(
        [new Claim("sub",subject),new Claim("roles",role)],"fixture"));
    private sealed class Provider: IInternalUserAccountCreation
    {
        public Guid Subject {get;}=Guid.NewGuid();
        public int Creations,Activations;
        public bool FailActivation,UnconfirmedCreation;
        public Task<Guid?> CreateDisabledInternalUserAsync(string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<bool> IsDisabledInternalUserAsync(Guid subject,string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,CancellationToken ct)
        {
            Assert.Equal("09120000123",mobile);Assert.Equal("نام",firstName);Assert.Equal("خانوادگی",lastName);
            Creations++;return Task.FromResult<Guid?>(UnconfirmedCreation?null:Subject);
        }
        public Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,CancellationToken ct)
            =>Task.FromResult(subject==Subject&&mobile=="09120000123"&&firstName=="نام"&&lastName=="خانوادگی");
        public Task<bool> ActivateInternalUserAsync(Guid subject,string mobile,AccountApprovalTarget target,CancellationToken ct)
        {
            Assert.Equal(Subject,subject);Assert.Equal(AccountApprovalTarget.InternalCreativeHouseUser,target);
            Activations++;return Task.FromResult(!FailActivation);
        }
    }
    [Fact]
    public async Task SingleIntentPinsProfileAndGrantsUntilVerifiedActivation()
    {
        await using var db=Db();
        var house=new Organization{Name="Aineh",Type="creative_house",Status="active"};
        var manager=new AppUser{ExternalSubject="unified-manager"};
        db.Organizations.Add(house);db.Users.Add(manager);
        db.Memberships.Add(new Membership{UserId=manager.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseManagerId});
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,manager);
        var actor=Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseManager);
        var cmd=new DefineUnifiedAinehUser(Guid.NewGuid(),"09120000123","نام","خانوادگی",["project.stop","project.reject"]);
        var provider=new Provider{FailActivation=true};
        async Task<IResult> Submit(DefineUnifiedAinehUser input,ClaimsPrincipal caller)
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.CreateUnifiedAsync("aineh",house.Id,input,caller,new DefaultHttpContext(),writer,provider,default);
        }
        Assert.Equal(400,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(cmd with{Operations=["identity.subordinate_access.manage"]},actor)).StatusCode);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Submit(cmd,Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseUser)));
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(cmd,actor)).StatusCode);
        var row=await db.InternalUserRequests.AsNoTracking().SingleAsync();
        await using(var cancelDb=Db())
        {
            var deniedCancel=await InternalUserRequestEndpoints.CancelAinehRequestAsync("aineh",house.Id,cmd.CommandId,
                new(Guid.NewGuid()),actor,new DefaultHttpContext(),cancelDb,default);
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(deniedCancel).StatusCode);
        }
        Assert.Equal(cmd.CommandId,row.ApprovalCommandId);
        Assert.NotNull(row.ApprovalAcceptanceEventId);
        Assert.Equal(1,provider.Creations);
        Assert.False(await db.Users.AsNoTracking().Where(u=>u.Id==row.ActivationUserId).Select(u=>u.IsActive).SingleAsync());
        Assert.False(await db.DelegatedCapabilityEvents.AnyAsync());
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(cmd with{FirstName="دیگر"},actor)).StatusCode);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(cmd with{Operations=["project.stop"]},actor)).StatusCode);
        provider.FailActivation=false;
        var result=Assert.IsType<InternalUserRequestView>(Assert.IsAssignableFrom<IValueHttpResult>(await Submit(cmd with{Operations=["project.reject","project.stop"]},actor)).Value);
        Assert.Equal("active",result.State);
        Assert.Equal(row.ActivationUserId,result.UserId);
        Assert.Equal(1,provider.Creations);Assert.Equal(2,provider.Activations);
        Assert.Equal(2,await db.DelegatedCapabilityEvents.CountAsync());
        Assert.Equal(2,await db.AuditEvents.CountAsync(a=>a.Action=="identity.delegation.recorded"));
        Assert.Equal("نام خانوادگی",await db.Users.AsNoTracking().Where(u=>u.Id==result.UserId).Select(u=>u.DisplayName).SingleAsync());
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(cmd,actor)).StatusCode);
        Assert.Equal(2,provider.Activations);
        await using var tx=await db.Database.BeginTransactionAsync();
        var worker=Caller(provider.Subject.ToString("D"),AccountRoleContract.CreativeHouseUser);
        var service=new ScopedCapabilityService(db);
        Assert.True(await service.AuthorizeAinehAsync(worker,"project.stop"));
        Assert.False(await service.AuthorizeAinehAsync(worker,"project.approve_assign"));
        Assert.False(await service.AuthorizeAinehPrincipalAsync(worker));
    }

    [Fact]
    public async Task UnknownCreationCanBeCancelledButNeverRecreatedOrActivated()
    {
        await using var db=Db();
        var house=new Organization{Name="Aineh",Type="creative_house",Status="active"};
        var other=new Organization{Name="Other",Type="emdad",Status="active"};
        var manager=new AppUser{ExternalSubject="cancel-manager"};
        db.Organizations.AddRange(house,other);db.Users.Add(manager);
        db.Memberships.Add(new Membership{UserId=manager.Id,OrganizationId=house.Id,RoleId=SystemRoles.CreativeHouseManagerId});
        await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"aineh",house.Id,manager);
        var actor=Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseManager);
        var command=new DefineUnifiedAinehUser(Guid.NewGuid(),"09120000123","نام","خانوادگی",["project.stop"]);
        var provider=new Provider{UnconfirmedCreation=true};
        async Task<IResult> Submit(DefineUnifiedAinehUser input)
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.CreateUnifiedAsync("aineh",house.Id,input,actor,new DefaultHttpContext(),writer,provider,default);
        }
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command)).StatusCode);
        var cancellation=new CancelAinehUserRequest(Guid.NewGuid());
        async Task<IResult> Cancel(Guid id,Guid org,ClaimsPrincipal caller)
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.CancelAinehRequestAsync("aineh",org,id,cancellation,caller,new DefaultHttpContext(),writer,default);
        }
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await Cancel(command.CommandId,house.Id,Caller(manager.ExternalSubject,AccountRoleContract.CreativeHouseUser)));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Cancel(command.CommandId,other.Id,actor));
        Assert.Equal(404,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Cancel(Guid.NewGuid(),house.Id,actor)).StatusCode);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Cancel(command.CommandId,house.Id,actor)).StatusCode);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Cancel(command.CommandId,house.Id,actor)).StatusCode);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command)).StatusCode);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command with{CommandId=Guid.NewGuid()})).StatusCode);
        await using(var writer=Db())
        {
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                await InternalUserRequestEndpoints.ProvisionDisabledAsync("aineh",house.Id,command.CommandId,actor,new DefaultHttpContext(),writer,provider,default)).StatusCode);
        }
        await using(var writer=Db())
        {
            Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
                await InternalUserRequestEndpoints.ActivateAsync("aineh",house.Id,command.CommandId,actor,new DefaultHttpContext(),writer,provider,default)).StatusCode);
        }
        var row=await db.InternalUserRequests.AsNoTracking().SingleAsync();
        Assert.NotNull(row.CancelledAtUtc);Assert.Null(row.ActivationUserId);
        Assert.Equal(1,provider.Creations);Assert.Equal(0,provider.Activations);
        Assert.Equal(1,await db.AuditEvents.CountAsync(x=>x.Action=="identity.internal_user_request.cancelled"));
        Assert.False(await db.DelegatedCapabilityEvents.AnyAsync());
        Assert.Equal(1,await db.Users.CountAsync());
    }
}
