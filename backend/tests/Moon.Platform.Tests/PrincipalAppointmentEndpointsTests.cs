using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PrincipalAppointmentEndpointsTests : IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private sealed class Eligibility(string? subject,string expectedRole=SystemRoles.ProductOwner):IPrincipalAppointmentEligibility
    {
        public Task<bool> CanAppointAsync(string s,string role,CancellationToken ct)=>Task.FromResult(s==subject&&role==expectedRole);
    }
    private sealed class Cleanup(bool succeeds):IPrincipalOnlineSessionTerminator
    {
        public List<string> Subjects{get;}=[];
        public Task<bool> TerminatePriorOnlineSessionsAsync(string subject,DateTimeOffset cutoff,CancellationToken ct)
        {Subjects.Add(subject);return Task.FromResult(succeeds);}
    }
    private static ClaimsPrincipal Caller(AppUser u,string role=SystemRoles.SystemAdmin)=>new(new ClaimsIdentity([new Claim("sub",u.ExternalSubject),new Claim("roles",role)],"fixture"));
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RoleAdminCanAppointButPendingAinehHasNoAuthority(bool staged)
    {
        var role=staged?AccountRoleContract.CreativeHouseManager:SystemRoles.ProductOwner;
        var roleId=staged?SystemRoles.CreativeHouseManagerId:SystemRoles.ProductOwnerId;
        await using var db=Db();
        var moon=new AppUser{ExternalSubject="fixture-moon"};
        var target=new AppUser{ExternalSubject="fixture-aineh"};
        var outsider=new AppUser{ExternalSubject="fixture-outsider"};
        var house=new Organization{Name="Fixture house",Type="creative_house"};
        db.Users.AddRange(moon,target,outsider);db.Organizations.Add(house);
        db.Memberships.Add(new Membership{UserId=target.Id,OrganizationId=house.Id,RoleId=roleId});
        await db.SaveChangesAsync();
        var cmd=new PrincipalAppointmentInput(target.Id,0,Guid.NewGuid());
        var yes=new Eligibility(target.ExternalSubject,role);var no=new Eligibility(null);
        var http=new DefaultHttpContext();
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await PrincipalAppointmentEndpoints.AppointAsync(house.Id,cmd,Caller(outsider,SystemRoles.Company),http,db,yes,default));
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await PrincipalAppointmentEndpoints.AppointAsync(house.Id,cmd,Caller(moon),http,db,no,default));
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAppointmentEndpoints.AppointAsync(house.Id,cmd,Caller(moon),http,db,yes,default)).StatusCode);
        var view=Assert.IsType<PrincipalPositionView>(Assert.IsAssignableFrom<IValueHttpResult>(await PrincipalAppointmentEndpoints.ReadAsync(house.Id,1,Caller(moon),http,db,default)).Value);
        Assert.Equal(PrincipalDesignationHistory.Pending,view.State);Assert.Equal(1,view.Revision);Assert.Equal(target.Id,view.RecordedUserId);
        Assert.Equal(target.Id,Assert.Single(view.Candidates).UserId);
        Assert.False(view.HasNextPage);
        Assert.Equal(409,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAppointmentEndpoints.AppointAsync(house.Id,cmd with{ExpectedRevision=1,CommandId=Guid.NewGuid()},Caller(moon),http,db,yes,default)).StatusCode);
        await using(var tx=await db.Database.BeginTransactionAsync())
            Assert.False((await new ScopedCapabilityService(db).AuthorizeAsync(Caller(target,role),"aineh",house.Id,"project.stop")).Allowed);
        Assert.Equal(1,await db.PrincipalDesignationEvents.CountAsync(x=>x.ScopeKey=="aineh"));
        var next=new AppUser{ExternalSubject="fixture-next"};
        db.Users.Add(next);db.Memberships.Add(new Membership{UserId=next.Id,OrganizationId=house.Id,RoleId=roleId});
        await db.SaveChangesAsync();
        var replace=new PrincipalAppointmentInput(next.Id,1,Guid.NewGuid());
        var cleanup=new Cleanup(false);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await PrincipalAppointmentEndpoints.ChangeAsync(house.Id,"REPLACE",replace,Caller(outsider,SystemRoles.Company),http,db,new Eligibility(next.ExternalSubject,role),cleanup,default));
        Assert.Empty(cleanup.Subjects);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAppointmentEndpoints.ChangeAsync(house.Id,"REPLACE",replace,Caller(moon),http,db,new Eligibility(next.ExternalSubject,role),cleanup,default)).StatusCode);
        Assert.Equal(target.ExternalSubject,Assert.Single(cleanup.Subjects));
        var after=Assert.IsType<PrincipalPositionView>(Assert.IsAssignableFrom<IValueHttpResult>(await PrincipalAppointmentEndpoints.ReadAsync(house.Id,1,Caller(moon),http,db,default)).Value);
        Assert.Equal(3,after.Revision);Assert.Equal(next.Id,after.RecordedUserId);Assert.Equal(PrincipalDesignationHistory.Pending,after.State);
        Assert.NotNull(after.PendingOnlineSessionCleanup);
        var success=new Cleanup(true);
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAppointmentEndpoints.RetryCleanupAsync(house.Id,after.PendingOnlineSessionCleanup!.Value,Caller(moon),http,db,success,default)).StatusCode);
        Assert.Equal(target.ExternalSubject,Assert.Single(success.Subjects));
        var revoke=new PrincipalAppointmentInput(next.Id,3,Guid.NewGuid());
        Assert.Equal(200,Assert.IsAssignableFrom<IStatusCodeHttpResult>(await PrincipalAppointmentEndpoints.ChangeAsync(house.Id,"REVOKE",revoke,Caller(moon),http,db,no,success,default)).StatusCode);
        var vacant=Assert.IsType<PrincipalPositionView>(Assert.IsAssignableFrom<IValueHttpResult>(await PrincipalAppointmentEndpoints.ReadAsync(house.Id,1,Caller(moon),http,db,default)).Value);
        Assert.Equal(PrincipalDesignationHistory.Vacant,vacant.State);Assert.Equal(4,vacant.Revision);Assert.Null(vacant.PendingOnlineSessionCleanup);
    }
}
