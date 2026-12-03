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
        public int Creations,Activations;
        public bool FailActivation;
        public Task<Guid?> CreateDisabledInternalUserAsync(string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<bool> IsDisabledInternalUserAsync(Guid subject,string mobile,CancellationToken ct)=>throw new InvalidOperationException();
        public Task<Guid?> CreateNamedDisabledInternalUserAsync(string mobile,string firstName,string lastName,CancellationToken ct)
        {
            Assert.Equal("09120000123",mobile);Assert.Equal("نام",firstName);Assert.Equal("خانوادگی",lastName);
            Creations++;return Task.FromResult<Guid?>(Subject);
        }
        public Task<bool> IsNamedDisabledInternalUserAsync(Guid subject,string mobile,string firstName,string lastName,CancellationToken ct)=>
            Task.FromResult(subject==Subject&&mobile=="09120000123"&&firstName=="نام"&&lastName=="خانوادگی");
        public Task<bool> ActivateInternalUserAsync(Guid subject,string mobile,AccountApprovalTarget target,CancellationToken ct)
        {
            Assert.Equal(Subject,subject);Assert.Equal("09120000123",mobile);
            Assert.Equal(AccountApprovalTarget.InternalMoonUser,target);
            Activations++;return Task.FromResult(!FailActivation);
        }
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
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await Submit(command).ConfigureAwait(false)).StatusCode);

        var row=await db.InternalUserRequests.SingleAsync();
        Assert.Equal("moon",row.Panel);Assert.Null(row.OrganizationId);
        Assert.Equal("نام",row.FirstName);Assert.Equal("خانوادگی",row.LastName);
        Assert.Equal(manager.ExternalSubject,row.DefinedBy);Assert.Equal(manager.ExternalSubject,row.ApprovedBy);
        Assert.Equal(command.CommandId,row.ApprovalCommandId);
        Assert.Null(row.ApprovalAcceptanceEventId);Assert.Null(row.InitialOperationsJson);
        Assert.Equal(1,provider.Creations);Assert.Equal(1,provider.Activations);
        var pending=await db.Users.SingleAsync(u=>u.ExternalSubject==provider.Subject.ToString("D"));
        Assert.False(pending.IsActive);Assert.Equal("نام خانوادگی",pending.DisplayName);
        Assert.False(await db.Memberships.AnyAsync(m=>m.UserId==pending.Id));

        provider.FailActivation=false;
        var retry=await Submit(command);
        var active=Assert.IsType<InternalUserRequestView>(Assert.IsAssignableFrom<IValueHttpResult>(retry).Value);
        Assert.Equal("active",active.State);Assert.Equal(pending.Id,active.UserId);
        Assert.Equal(1,provider.Creations);Assert.Equal(2,provider.Activations);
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
