using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class AinehPrincipalInventoryTests : IAsyncLifetime
{
    private readonly string _testConnection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(_testConnection).Options);

    public async Task InitializeAsync()
    {
        await using var db=Db();
        await db.Database.MigrateAsync();
    }

    public async Task DisposeAsync()
    {
        await using var db=Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }

    private static ClaimsPrincipal Principal(string subject, string role) =>
        new(new ClaimsIdentity([new Claim("sub",subject), new Claim("roles",role)],"fixture"));

    [Fact]
    public async Task ActiveAdminFilterRejectsStaleTokenAfterDeactivationBeforeInvokingHandler()
    {
        await using var db=Db();
        var admin=new AppUser {ExternalSubject="filter-admin"};
        var inactive=new AppUser {ExternalSubject="filter-inactive",IsActive=false};
        db.Users.AddRange(admin,inactive);
        await db.SaveChangesAsync();
        using var services=new ServiceCollection().AddSingleton(db).BuildServiceProvider();
        var filter=new ActiveMoonAdminFilter();
        var calls=0;
        async Task<object?> Invoke(ClaimsPrincipal principal)
        {
            var http=new DefaultHttpContext {User=principal,RequestServices=services};
            var context=new DefaultEndpointFilterInvocationContext(http);
            var result=await filter.InvokeAsync(context,_ =>
            {
                calls++;
                return ValueTask.FromResult<object?>(Results.NoContent());
            });
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            return result;
        }
        var originalToken=Principal(admin.ExternalSubject,SystemRoles.SystemAdmin);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(new ClaimsPrincipal()));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(Principal(admin.ExternalSubject,SystemRoles.ProductOwner)));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(Principal(inactive.ExternalSubject,SystemRoles.SystemAdmin)));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(Principal("missing",SystemRoles.SystemAdmin)));
        // Central role authority does not require an independent designation.
        var ambiguous=new ClaimsPrincipal(new ClaimsIdentity([
            new Claim("sub",admin.ExternalSubject),new Claim("sub",inactive.ExternalSubject),
            new Claim("roles",SystemRoles.SystemAdmin)],"fixture"));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(ambiguous));
        Assert.Equal(0,calls);
        Assert.Empty(await db.PrincipalDesignationEvents.ToListAsync());
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.NoContent>(await Invoke(originalToken));
        Assert.Equal(1,calls);
        // Same signed identity after persisted status changes in a separate context.
        await using(var writer=Db())
        {
            var stored=await writer.Users.SingleAsync(x=>x.Id==admin.Id);
            stored.IsActive=false;
            await writer.SaveChangesAsync();
        }
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Invoke(originalToken));
        Assert.Equal(1,calls);
    }

    [Fact]
    public async Task InventoryRequiresActiveSignedAdminAndNeverInfersPrincipalAuthority()
    {
        await using var db=Db();
        var admin=new AppUser {ExternalSubject="admin-fixture"};
        var owner=new AppUser {ExternalSubject="owner-fixture",DisplayName="Owner"};
        var second=new AppUser {ExternalSubject="second-fixture",DisplayName="Second"};
        var disabled=new AppUser {ExternalSubject="disabled-fixture",IsActive=false};
        var house=new Organization {Name="Aineh",Type="creative_house"};
        var org=new Organization {Name="Other",Type="supervisor"};
        db.Users.AddRange(admin,owner,second,disabled);
        db.Organizations.AddRange(house,org);
        var first=new Membership {UserId=owner.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId};
        var other=new Membership {UserId=second.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId};
        db.Memberships.AddRange(first,other,
            new Membership {UserId=disabled.Id,OrganizationId=house.Id,RoleId=SystemRoles.ProductOwnerId},
            new Membership {UserId=owner.Id,OrganizationId=house.Id,RoleId=SystemRoles.EvaluatorId},
            new Membership {UserId=owner.Id,OrganizationId=org.Id,RoleId=SystemRoles.ProductOwnerId});
        await db.SaveChangesAsync();
        async Task<IResult> Read(string subject,string role)
        {
            var http=new DefaultHttpContext();
            var result=await AinehPrincipalInventoryEndpoints.ReadAsync(Principal(subject,role),http,db,CancellationToken.None);
            Assert.Equal("no-store",http.Response.Headers.CacheControl.ToString());
            return result;
        }
        async Task<AinehPrincipalInventoryView> View() =>
            Assert.IsType<AinehPrincipalInventoryView>(((IValueHttpResult)await Read(admin.ExternalSubject,SystemRoles.SystemAdmin)).Value);

        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(owner.ExternalSubject,SystemRoles.ProductOwner));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read(disabled.ExternalSubject,SystemRoles.SystemAdmin));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Read("unknown",SystemRoles.SystemAdmin));
        var view=await View();
        Assert.Equal(house.Id,Assert.Single(view.Contexts).OrganizationId);
        Assert.Equal(2,view.ActiveCanonicalMemberships.Count);
        Assert.Contains(view.ActiveCanonicalMemberships,x=>x.MembershipId==first.Id);
        Assert.Contains(view.ActiveCanonicalMemberships,x=>x.MembershipId==other.Id);
        Assert.All(view.ActiveCanonicalMemberships,x=>Assert.Equal(house.Id,x.OrganizationId));
        Assert.False(view.AppointmentEnabled);
        Assert.Contains("moon_principal_bootstrap_contract_pending",view.Blockers);
        other.IsActive=false;
        await db.SaveChangesAsync();
        var single=await View();
        Assert.Equal(first.Id,Assert.Single(single.ActiveCanonicalMemberships).MembershipId);
        Assert.False(single.AppointmentEnabled);
        house.Status="inactive";
        await db.SaveChangesAsync();
        var inactive=await View();
        Assert.Empty(inactive.ActiveCanonicalMemberships);
        Assert.Contains("single_active_aineh_context_not_established",inactive.Blockers);
        house.Status="active";
        db.Organizations.Add(new Organization {Name="Unexpected second house",Type="creative_house"});
        await db.SaveChangesAsync();
        Assert.Contains("single_active_aineh_context_not_established",(await View()).Blockers);
        Assert.Empty(await db.AuditEvents.ToListAsync());
        Assert.Equal(5,await db.Memberships.CountAsync());
    }
}
