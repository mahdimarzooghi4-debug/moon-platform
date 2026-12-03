using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class UnifiedMoonUserTests : IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}

    private static ClaimsPrincipal Caller(string subject,string role)=>new(new ClaimsIdentity(
        [new Claim("sub",subject),new Claim("roles",role)],"fixture"));

    private sealed class Provider : IInternalUserAccountCreation
    {
        public Guid Subject {get;}=Guid.NewGuid();
        public int Creations,CreateAttempts,Recoveries,Activations;
        public bool FailActivation,FailCreateAcknowledgement;
        public bool ExternalAccountExists;
        public Guid CreatedForRequest;
        public Task<Guid?> CreateDisabledInternalUserAsync(string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<bool> IsDisabledInternalUserAsync(Guid subject,string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,CancellationToken ct)
            => CreateNamedDisabledInternalUserAsync(mobile,firstName,lastName,Guid.Empty,ct);
        public Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        {
            Assert.Equal("09120000123",mobile);Assert.Equal("نام",firstName);Assert.Equal("خانوادگی",lastName);
            CreateAttempts++;
            if(ExternalAccountExists)return Task.FromResult<Guid?>(null);
            ExternalAccountExists=true;Creations++;CreatedForRequest=requestId;
            if(FailCreateAcknowledgement){FailCreateAcknowledgement=false;throw new HttpRequestException("creation acknowledgement lost");}
            return Task.FromResult<Guid?>(Subject);
        }
        public Task<Guid?> FindNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)
        {
            Recoveries++;
            return Task.FromResult<Guid?>(ExternalAccountExists&&CreatedForRequest==requestId?Subject:null);
        }
        public Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,CancellationToken ct)=>
            Task.FromResult(subject==Subject&&mobile=="09120000123"&&firstName=="نام"&&lastName=="خانوادگی");
        public Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,Guid requestId,CancellationToken ct)=>
            Task.FromResult(subject==Subject&&mobile=="09120000123"&&firstName=="نام"&&lastName=="خانوادگی"&&CreatedForRequest==requestId);
        public Task<bool> ActivateInternalUserAsync(Guid subject,string mobile,AccountApprovalTarget target,CancellationToken ct)
        {
            Assert.Equal(Subject,subject);Assert.Equal("09120000123",mobile);
            Assert.Equal(AccountApprovalTarget.InternalMoonUser,target);
            Activations++;return Task.FromResult(!FailActivation);
        }
    }

    [Fact]
    public async Task LostCreateAcknowledgementIsRecoveredOnlyForTheSameRequest()
    {
        await using var db=Db();
        var manager=new AppUser{ExternalSubject="moon-lost-ack-manager"};
        db.Users.Add(manager);await db.SaveChangesAsync();
        var actor=Caller(manager.ExternalSubject,SystemRoles.SystemAdmin);
        var command=new DefineUnifiedMoonUser(Guid.NewGuid(),"09120000123","نام","خانوادگی");
        var provider=new Provider{FailCreateAcknowledgement=true};
        async Task<IResult> Submit()
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.CreateUnifiedMoonAsync("moon",null,command,actor,
                new DefaultHttpContext(),writer,provider,default);
        }
        var first=await Submit();
        Assert.Equal(503,Assert.IsAssignableFrom<IStatusCodeHttpResult>(first).StatusCode);
        var pending=await db.InternalUserRequests.AsNoTracking().SingleAsync();
        Assert.NotNull(pending.ProvisioningStartedAtUtc);
        Assert.Null(pending.KeycloakSubject);
        Assert.Null(pending.ActivatedAtUtc);
        var retry=await Submit();
        var active=Assert.IsType<InternalUserRequestView>(Assert.IsAssignableFrom<IValueHttpResult>(retry).Value);
        Assert.Equal("active",active.State);
        var completed=await db.InternalUserRequests.AsNoTracking().SingleAsync();
        Assert.Equal(command.CommandId,completed.Id);
        Assert.Equal(provider.Subject,completed.KeycloakSubject);
        Assert.Equal(1,provider.Creations);
        Assert.Equal(2,provider.CreateAttempts);
        Assert.Equal(1,provider.Recoveries);
        Assert.Equal(1,provider.Activations);
    }

    [Fact]
    public async Task ExistingAccountWithoutTheSameRequestMarkerIsNeverAdopted()
    {
        await using var db=Db();
        var manager=new AppUser{ExternalSubject="moon-foreign-account-manager"};
        db.Users.Add(manager);await db.SaveChangesAsync();
        var actor=Caller(manager.ExternalSubject,SystemRoles.SystemAdmin);
        var command=new DefineUnifiedMoonUser(Guid.NewGuid(),"09120000123","نام","خانوادگی");
        var provider=new Provider{ExternalAccountExists=true,CreatedForRequest=Guid.NewGuid(),Creations=1};
        await using var writer=Db();
        var result=await InternalUserRequestEndpoints.CreateUnifiedMoonAsync("moon",null,command,actor,
            new DefaultHttpContext(),writer,provider,default);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode);
        var row=await db.InternalUserRequests.SingleAsync();
        Assert.Null(row.KeycloakSubject);
        Assert.Null(row.ActivationUserId);
        Assert.Null(row.ActivatedAtUtc);
        Assert.Equal(0,provider.Activations);
        Assert.Equal(1,provider.Recoveries);
    }

    [Fact]
    public async Task OneManagerActionCreatesNamedInternalMoonUserAndRetryNeverDuplicates()
    {
        await using var db=Db();
        var manager=new AppUser{ExternalSubject="unified-moon-manager"};
        db.Users.Add(manager);await db.SaveChangesAsync();
        var actor=Caller(manager.ExternalSubject,SystemRoles.SystemAdmin);
        var command=new DefineUnifiedMoonUser(Guid.NewGuid(),"09120000123","نام","خانوادگی");
        var provider=new Provider{FailActivation=true};

        async Task<IResult> Submit(DefineUnifiedMoonUser input,ClaimsPrincipal? caller=null)
        {
            await using var writer=Db();
            return await InternalUserRequestEndpoints.CreateUnifiedMoonAsync("moon",null,input,caller??actor,
                new DefaultHttpContext(),writer,provider,default);
        }

        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await Submit(command,Caller(manager.ExternalSubject,SystemRoles.Finance)));
        Assert.Equal(0,provider.Creations);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command)).StatusCode);

        var row=await db.InternalUserRequests.SingleAsync();
        Assert.Equal("moon",row.Panel);Assert.Null(row.OrganizationId);
        Assert.Equal("نام",row.FirstName);Assert.Equal("خانوادگی",row.LastName);
        Assert.Equal(manager.ExternalSubject,row.DefinedBy);Assert.Equal(manager.ExternalSubject,row.ApprovedBy);
        Assert.Equal(command.CommandId,row.ApprovalCommandId);
        Assert.Null(row.ApprovalAcceptanceEventId);Assert.Null(row.InitialOperationsJson);
        Assert.Equal(1,provider.Creations);Assert.Equal(1,provider.CreateAttempts);Assert.Equal(1,provider.Activations);
        var pending=await db.Users.SingleAsync(u=>u.ExternalSubject==provider.Subject.ToString("D"));
        Assert.False(pending.IsActive);Assert.Equal("نام خانوادگی",pending.DisplayName);
        Assert.False(await db.Memberships.AnyAsync(m=>m.UserId==pending.Id));

        provider.FailActivation=false;
        var retry=await Submit(command);
        var active=Assert.IsType<InternalUserRequestView>(Assert.IsAssignableFrom<IValueHttpResult>(retry).Value);
        Assert.Equal("active",active.State);Assert.Equal(pending.Id,active.UserId);
        Assert.Equal(1,provider.Creations);Assert.Equal(1,provider.CreateAttempts);Assert.Equal(2,provider.Activations);
        Assert.False(await db.Memberships.AnyAsync(m=>m.UserId==pending.Id));
        Assert.False(await db.DelegatedCapabilityEvents.AnyAsync());
        Assert.False(await db.PrincipalDesignationEvents.AnyAsync());
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command)).StatusCode);
        Assert.Equal(1,provider.Creations);Assert.Equal(2,provider.Activations);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await Submit(command with{FirstName="نام دیگر"})).StatusCode);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(
            await Submit(command with{CommandId=Guid.NewGuid()})).StatusCode);
    }
}
