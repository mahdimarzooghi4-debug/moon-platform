using System.Net;
using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.CompanyRegistration;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.StartupRegistration;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class CompanyApprovalTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>()
        .UseNpgsql(connection).AddInterceptors(new LedgerIntegrityInterceptor()).Options);
    public async Task InitializeAsync()
    {
        await using var db = Db();
        await db.Database.MigrateAsync();
    }
    public async Task DisposeAsync()
    {
        await using var db = Db();
        await TestPostgresDatabase.DeleteAsync(db);
    }

    internal static CompanyApplication Application() => new()
    {
        NationalIdentifier = "12345678901", Name = "Fixture company", RegistrationNumber = "1",
        LegalForm = "fixture", RegistrationDate = "1405/01/01", ActivityField = "fixture",
        Province = "fixture", City = "fixture", Address = "fixture", PostalCode = "1234567890",
        RepresentativeFirstName = "Fixture", RepresentativeLastName = "Person",
        RepresentativeNationalId = "1234567890", RepresentativePosition = "fixture",
        Mobile = "09000000000", Email = "test@example.invalid", EconomicCode = "fixture",
        TaxIdentifier = "fixture", TaxFileStatus = "fixture", TrackingCode = "0123456789",
        Status = "pending_review", RepresentativeLetter = "%PDF-"u8.ToArray(),
        EstablishmentNotice = "%PDF-"u8.ToArray(), ArticlesOfAssociation = "%PDF-"u8.ToArray(),
        LatestChangesNotice = "%PDF-"u8.ToArray()
    };

    [Fact]
    public async Task UncertainEnableLeavesAllMoonAccessInactiveAndRetryApprovesOnce()
    {
        var application = Application();
        var adminUser = new AppUser { ExternalSubject = "fixture-admin" };
        var successorUser = new AppUser { ExternalSubject = "fixture-successor" };
        await using (var seed = Db())
        {
            seed.CompanyApplications.Add(application);
            seed.Users.AddRange(adminUser, successorUser);
            await seed.SaveChangesAsync();
        }
        var subject = Guid.NewGuid().ToString("D");
        var admin = new CurrentIdentity(adminUser.Id, adminUser.ExternalSubject, null, true, [SystemRoles.SystemAdmin], []);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["CompanyRegistration:ReviewEnabled"] = "true",
            ["CompanyRegistration:ApprovalEnabled"] = "true",
            ["KeycloakProvisioning:Authority"] = "https://fixture.invalid/realms/moon",
            ["KeycloakProvisioning:ClientSecret"] = "fixture"
        }).Build();
        var handler = new ProvisioningHandler(subject, SystemRoles.Company);
        using var http = new HttpClient(handler);
        var keycloak = new KeycloakAccountClient(http, config);
        async Task<IResult> Approve(bool confirm, CurrentIdentity actor)
        {
            await using var db = Db();
            return await CompanyApplicationReviewEndpoints.ApproveAsync(application.Id, new(confirm),
                Caller(actor), new DefaultHttpContext(), new FixedIdentity(actor), config, db,
                new AuditWriter(db), keycloak, CancellationToken.None);
        }
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await Approve(true, admin with { IdentityRoles = [SystemRoles.ProductOwner] }));
        Assert.Equal(400, ((IStatusCodeHttpResult)await Approve(false, admin)).StatusCode);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await Approve(true, admin with { ExternalSubject = "unpersisted-admin" }));
        Assert.Equal(0, handler.Creates);
        handler.WrongMobile = true;
        Assert.Equal(409, ((IStatusCodeHttpResult)await Approve(true, admin)).StatusCode);
        Assert.Equal(0, handler.RoleAssignments);
        Assert.Equal(0, handler.Enables);
        handler.WrongMobile = false;
        handler.UnexpectedRole = true;
        Assert.Equal(409, ((IStatusCodeHttpResult)await Approve(true, admin)).StatusCode);
        Assert.Equal(0, handler.RoleAssignments);
        Assert.Equal(0, handler.Enables);
        handler.UnexpectedRole = false;
        handler.IgnoreRoleAssignment = true;
        Assert.Equal(409, ((IStatusCodeHttpResult)await Approve(true, admin)).StatusCode);
        Assert.Equal(1, handler.RoleAssignments);
        Assert.Equal(0, handler.Enables);
        handler.IgnoreRoleAssignment = false;
        await Assert.ThrowsAsync<HttpRequestException>(() => Approve(true, admin));
        await using (var pending = Db())
        {
            Assert.Equal("pending_activation", (await pending.CompanyApplications.SingleAsync()).Status);
            Assert.False((await pending.Users.SingleAsync(x => x.ExternalSubject == subject)).IsActive);
            Assert.False((await pending.Memberships.SingleAsync()).IsActive);
            Assert.Equal("pending_activation", (await pending.Organizations.SingleAsync()).Status);
            Assert.Empty(await pending.OutboxMessages.ToListAsync());
        }
        var successor = admin with { UserId = successorUser.Id, ExternalSubject = successorUser.ExternalSubject };
        Assert.Equal(204, ((IStatusCodeHttpResult)await Approve(true, successor)).StatusCode);
        Assert.Equal(204, ((IStatusCodeHttpResult)await Approve(true, admin)).StatusCode);
        await using var verify = Db();
        var approved = await verify.CompanyApplications.SingleAsync();
        Assert.Equal("approved", approved.Status);
        Assert.Equal(subject, approved.ActivationSubject);
        Assert.True((await verify.Users.SingleAsync(x => x.ExternalSubject == subject)).IsActive);
        Assert.True((await verify.Memberships.SingleAsync()).IsActive);
        Assert.Equal("active", (await verify.Organizations.SingleAsync()).Status);
        var notice = await verify.OutboxMessages.SingleAsync();
        Assert.Equal(RegistrationSmsNotice.Approved, notice.EventType);
        Assert.Equal("company_application", notice.AggregateType);
        Assert.Equal(1, handler.Creates);
        Assert.Equal(1, handler.Enables);
        Assert.Equal(2, handler.RoleAssignments); // first POST deliberately not applied
    }

    [Fact]
    public async Task CompanyReviewListSearchUsesAuthoritativeRepresentativeAndMobileBeforePagination()
    {
        await using var db = Db();
        var app = Application();
        db.CompanyApplications.Add(app);
        await db.SaveChangesAsync();
        var admin = new CurrentIdentity(Guid.NewGuid(), "list-admin", null, true, [SystemRoles.SystemAdmin], []);
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["CompanyRegistration:ReviewEnabled"] = "true"
        }).Build();
        async Task<IResult> List(string? q, int page = 1, CurrentIdentity? actor = null)
        {
            var context = new DefaultHttpContext();
            var result = await CompanyApplicationReviewEndpoints.ListAsync(page, q, new ClaimsPrincipal(), context,
                new FixedIdentity(actor ?? admin), config, db, new AuditWriter(db), CancellationToken.None);
            if (result is IStatusCodeHttpResult { StatusCode: 200 })
                Assert.Equal("no-store", context.Response.Headers.CacheControl.ToString());
            return result;
        }
        foreach (var term in new[] { "fixture COMPANY", "Fixture Person", "Person", "۰۹۰۰۰۰۰۰۰۰۰", "٠٩٠٠٠٠٠٠٠٠٠" })
        {
            var result = await List(term);
            var row = Assert.Single(Assert.IsType<List<CompanyApplicationSummary>>(((IValueHttpResult)result).Value));
            Assert.Equal(app.Id, row.Id);
            Assert.Equal(app.RepresentativeFirstName, row.RepresentativeFirstName);
            Assert.Equal(app.RepresentativeLastName, row.RepresentativeLastName);
            Assert.Equal(app.Mobile, row.Mobile);
            Assert.Equal(app.TrackingCode, row.TrackingCode);
        }
        Assert.Empty(Assert.IsType<List<CompanyApplicationSummary>>(((IValueHttpResult)await List("%")).Value));
        Assert.Empty(Assert.IsType<List<CompanyApplicationSummary>>(((IValueHttpResult)await List("missing")).Value));
        Assert.Empty(Assert.IsType<List<CompanyApplicationSummary>>(((IValueHttpResult)await List("Fixture", 2)).Value));
        Assert.Equal(400, ((IStatusCodeHttpResult)await List(new string('x', 201))).StatusCode);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await List(null, actor: admin with { IdentityRoles = [SystemRoles.Company] }));
        var audits = await db.AuditEvents.Where(x => x.Action == "company_application.list_read").ToListAsync();
        Assert.Equal(8, audits.Count);
    }


    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupApplicationCanBeRejectedWithReasonOnlyBeforeProvisioning(bool staged)
    {
        var managerRole = staged ? AccountRoleContract.CreativeHouseManager : SystemRoles.ProductOwner;
        var managerRoleId = staged ? SystemRoles.CreativeHouseManagerId : SystemRoles.ProductOwnerId;
        var internalRole = staged ? AccountRoleContract.CreativeHouseUser : SystemRoles.ProductOwner;
        var internalRoleId = staged ? SystemRoles.CreativeHouseUserId : SystemRoles.ProductOwnerId;
        var application = new StartupApplication { TrackingCode="startup-reject-fixture", Name="Fixture startup",
            ContactName="Fixture Person", Mobile="09000000000", Email="startup@example.invalid", Description="Fixture" };
        var pendingOrganization = new Organization { Name="Pending startup", Type="startup", Status="pending_activation" };
        var pendingUser = new AppUser { ExternalSubject="startup-pending-subject", IsActive=false };
        var pendingApplication = new StartupApplication { TrackingCode="startup-pending-fixture", Name="Pending startup",
            ContactName="Pending Person", Mobile="09000000001", Email="pending@example.invalid", Description="Fixture",
            Status="pending_activation", ActivationSubject=pendingUser.ExternalSubject, ActivatedOrganizationId=pendingOrganization.Id };
        var manager = new AppUser { ExternalSubject="aineh-reject-manager" };
        var internalUser = new AppUser { ExternalSubject="aineh-reject-internal" };
        var house = new Organization { Name="Aineh", Type="creative_house", Status="active" };
        var membership = new Membership { UserId=manager.Id, OrganizationId=house.Id, RoleId=managerRoleId };
        var internalMembership = new Membership { UserId=internalUser.Id, OrganizationId=house.Id, RoleId=internalRoleId };
        var pendingMembership = new Membership { UserId=pendingUser.Id, OrganizationId=pendingOrganization.Id, RoleId=SystemRoles.StartupId, IsActive=false };
        await using (var seed=Db())
        {
            seed.StartupApplications.AddRange(application,pendingApplication);
            seed.Users.AddRange(manager,internalUser,pendingUser);
            seed.Organizations.AddRange(house,pendingOrganization);
            seed.Memberships.AddRange(membership,internalMembership,pendingMembership);
            await seed.SaveChangesAsync();
            await PrincipalAcceptanceFixture.AcceptAsync(seed,"aineh",house.Id,manager);
        }
        var actor = new CurrentIdentity(manager.Id,manager.ExternalSubject,null,true,[managerRole],
            [new CurrentMembership(membership.Id,house.Id,"Aineh","creative_house",managerRole,"Manager")]);
        var subordinate = new CurrentIdentity(internalUser.Id,internalUser.ExternalSubject,null,true,[internalRole],
            [new CurrentMembership(internalMembership.Id,house.Id,"Aineh","creative_house",internalRole,"Internal")]);
        async Task<IResult> Reject(CurrentIdentity who,RejectStartupApplicationRequest input,Guid? target=null)
        {
            await using var db=Db();
            return await StartupRegistrationEndpoints.RejectAsync(target??application.Id,input,Caller(who),
                new DefaultHttpContext(),new FixedIdentity(who),db,new AuditWriter(db),CancellationToken.None);
        }
        var command = new RejectStartupApplicationRequest(true,"INSUFFICIENT_DOCUMENTS",Guid.NewGuid());
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Reject(actor with {IdentityRoles=[SystemRoles.SystemAdmin]},command));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Reject(actor with {Memberships=[]},command));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Reject(subordinate,command));
        Assert.Equal(400,((IStatusCodeHttpResult)await Reject(actor,command with {ConfirmReview=false})).StatusCode);
        Assert.Equal(400,((IStatusCodeHttpResult)await Reject(actor,command with {Reason="   " })).StatusCode);
        Assert.Equal(400,((IStatusCodeHttpResult)await Reject(actor,command with {Reason="دلیل دلخواه"})).StatusCode);
        Assert.Equal(400,((IStatusCodeHttpResult)await Reject(actor,command with {Reason=new string('x',2001)})).StatusCode);
        Assert.Equal(400,((IStatusCodeHttpResult)await Reject(actor,command with {CommandId=Guid.Empty})).StatusCode);
        Assert.Equal(204,((IStatusCodeHttpResult)await Reject(actor,command)).StatusCode);
        Assert.Equal(204,((IStatusCodeHttpResult)await Reject(actor,command)).StatusCode);
        Assert.Equal(409,((IStatusCodeHttpResult)await Reject(actor,command with {Reason="NO_TEAM"})).StatusCode);
        Assert.Equal(409,((IStatusCodeHttpResult)await Reject(actor,command with {CommandId=Guid.NewGuid()})).StatusCode);
        Assert.Equal(409,((IStatusCodeHttpResult)await Reject(actor,command with {CommandId=Guid.NewGuid()},pendingApplication.Id)).StatusCode);
        await using var verify=Db();
        var rejected=await verify.StartupApplications.SingleAsync(x=>x.Id==application.Id);
        Assert.Equal("rejected",rejected.Status);
        Assert.Equal("ناکافی بودن مستندات",rejected.RejectionReason);
        Assert.Null(rejected.ActivationSubject);
        Assert.Null(rejected.ActivatedOrganizationId);
        var pending=await verify.StartupApplications.SingleAsync(x=>x.Id==pendingApplication.Id);
        Assert.Equal("pending_activation",pending.Status);
        Assert.Null(pending.RejectionReason);
        Assert.Equal(3,await verify.Users.CountAsync());
        Assert.Equal(2,await verify.Organizations.CountAsync());
        Assert.Equal(3,await verify.Memberships.CountAsync());
        var message = Assert.Single(await verify.OutboxMessages.ToListAsync());
        Assert.Equal(RegistrationSmsNotice.Rejected, message.EventType);
        Assert.Equal(application.Id.ToString("D"), message.AggregateId);
        Assert.Equal("{}", message.PayloadJson);
        Assert.Null(message.PublishedAtUtc);
        var audits=await verify.AuditEvents.Where(x=>x.Action=="startup_application.rejected").ToListAsync();
        Assert.Single(audits);
        Assert.Equal(manager.ExternalSubject,audits[0].ActorSubject);
        Assert.Equal(application.Id.ToString("D"),audits[0].SubjectId);
        using var auditPayload = System.Text.Json.JsonDocument.Parse(audits[0].AfterJson ?? "{}");
        Assert.Equal("ناکافی بودن مستندات", auditPayload.RootElement.GetProperty("RejectionReason").GetString());
        Assert.Equal(command.Reason, auditPayload.RootElement.GetProperty("RejectionReasonCode").GetString());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StartupActivationUncertainEnableRemainsDisabledAndRetriesExactlyOnce(bool staged)
    {
        var managerRole = staged ? AccountRoleContract.CreativeHouseManager : SystemRoles.ProductOwner;
        var managerRoleId = staged ? SystemRoles.CreativeHouseManagerId : SystemRoles.ProductOwnerId;
        var internalRole = staged ? AccountRoleContract.CreativeHouseUser : SystemRoles.ProductOwner;
        var internalRoleId = staged ? SystemRoles.CreativeHouseUserId : SystemRoles.ProductOwnerId;
        var application = new StartupApplication { TrackingCode="startup-fixture", Name="Fixture startup", ContactName="Fixture Person",
            Mobile="09000000000", Email="startup@example.invalid", Description="Fixture" };
        var manager = new AppUser { ExternalSubject = "aineh-fixture" };
        var internalUser = new AppUser { ExternalSubject = "aineh-internal" };
        var house = new Organization { Name = "Aineh", Type = "creative_house", Status = "active" };
        var membership = new Membership { UserId = manager.Id, OrganizationId = house.Id, RoleId = managerRoleId };
        var internalMembership = new Membership { UserId = internalUser.Id, OrganizationId = house.Id, RoleId = internalRoleId };
        await using(var seed=Db())
        {
            seed.StartupApplications.Add(application);
            seed.Users.AddRange(manager, internalUser);
            seed.Organizations.Add(house);
            seed.Memberships.AddRange(membership, internalMembership);
            await seed.SaveChangesAsync();
            await PrincipalAcceptanceFixture.AcceptAsync(seed, "aineh", house.Id, manager);
        }
        var subject=Guid.NewGuid().ToString("D");
        var actor=new CurrentIdentity(manager.Id,manager.ExternalSubject,null,true,[managerRole],
            [new CurrentMembership(membership.Id,house.Id,"Aineh","creative_house",managerRole,"Manager")]);
        var subordinate=new CurrentIdentity(internalUser.Id,internalUser.ExternalSubject,null,true,[internalRole],
            [new CurrentMembership(internalMembership.Id,house.Id,"Aineh","creative_house",internalRole,"Internal")]);
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
        {
            ["KeycloakProvisioning:Authority"]="https://fixture.invalid/realms/moon",
            ["KeycloakProvisioning:ClientSecret"]="fixture"
        }).Build();
        var handler=new ProvisioningHandler(subject, SystemRoles.Startup);
        using var http=new HttpClient(handler);
        var keycloak=new KeycloakAccountClient(http,config);
        async Task<IResult> Approve(CurrentIdentity who,bool confirm)
        {
            await using var db=Db();
            return await StartupRegistrationEndpoints.ApproveAsync(application.Id,new(confirm),Caller(who),new DefaultHttpContext(),
                new FixedIdentity(who),db,new AuditWriter(db),keycloak,CancellationToken.None);
        }
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(
            await Approve(actor with { IdentityRoles=[SystemRoles.SystemAdmin] },true));
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Approve(actor with { Memberships=[] },true));
        Assert.Equal(400,((IStatusCodeHttpResult)await Approve(actor,false)).StatusCode);
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Approve(subordinate,true));
        Assert.Equal(0,handler.Creates);
        await Assert.ThrowsAsync<HttpRequestException>(()=>Approve(actor,true));
        await using(var pending=Db())
        {
            var row=await pending.StartupApplications.SingleAsync();
            Assert.Equal("pending_activation",row.Status);
            var startup = await pending.Organizations.SingleAsync(x => x.Type == "startup");
            Assert.Equal(startup.Id,row.ActivatedOrganizationId);
            Assert.Equal("pending_activation",startup.Status);
            Assert.False((await pending.Users.SingleAsync(x => x.ExternalSubject == subject)).IsActive);
            Assert.False((await pending.Memberships.SingleAsync(x => x.OrganizationId == startup.Id)).IsActive);
            Assert.Empty(await pending.OutboxMessages.ToListAsync());
        }
        Assert.IsAssignableFrom<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Approve(subordinate,true));
        Assert.Equal(1,handler.Enables);
        Assert.Equal(204,((IStatusCodeHttpResult)await Approve(actor,true)).StatusCode);
        Assert.Equal(204,((IStatusCodeHttpResult)await Approve(actor,true)).StatusCode);
        await using var verify=Db();
        Assert.Equal("approved",(await verify.StartupApplications.SingleAsync()).Status);
        Assert.True((await verify.Users.SingleAsync(x => x.ExternalSubject == subject)).IsActive);
        var activeStartup = await verify.Organizations.SingleAsync(x => x.Type == "startup");
        Assert.True((await verify.Memberships.SingleAsync(x => x.OrganizationId == activeStartup.Id)).IsActive);
        Assert.Equal("active",activeStartup.Status);
        Assert.Single(await verify.OutboxMessages.ToListAsync());
        Assert.Equal(1,handler.Creates);Assert.Equal(1,handler.Enables); Assert.Equal(1,handler.RoleAssignments);
    }

    private static ClaimsPrincipal Caller(CurrentIdentity identity) =>
        new(new ClaimsIdentity(new[] { new Claim("sub", identity.ExternalSubject) }
            .Concat(identity.IdentityRoles.Select(role => new Claim("roles", role))), "fixture", "name", "roles"));

    private sealed class FixedIdentity(CurrentIdentity identity) : IIdentitySyncService
    {
        public Task<CurrentIdentity?> GetCurrentAsync(ClaimsPrincipal principal, CancellationToken cancellationToken = default)
            => Task.FromResult<CurrentIdentity?>(identity);
        public Task<CurrentIdentity> SyncAsync(ClaimsPrincipal principal, string correlationId, string? ipAddress,
            CancellationToken cancellationToken = default) => Task.FromResult(identity);
    }

    private sealed class ProvisioningHandler(string subject, string role) : HttpMessageHandler
    {
        public int Creates { get; private set; }
        public int Enables { get; private set; }
        public int RoleAssignments { get; private set; }
        public bool WrongMobile { get; set; }
        public bool UnexpectedRole { get; set; }
        public bool IgnoreRoleAssignment { get; set; }
        private bool enabled;
        private bool assigned;
        private readonly string roleId = Guid.NewGuid().ToString("D");
        private readonly string otherId = Guid.NewGuid().ToString("D");
        private HttpResponseMessage Json(object value) => new(HttpStatusCode.OK)
        { Content = System.Net.Http.Json.JsonContent.Create(value) };
        private object Role() => new { id = roleId, name = role, clientRole = false, composite = false };
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (request.RequestUri!.AbsolutePath.EndsWith("/token", StringComparison.Ordinal))
                return new(HttpStatusCode.OK) { Content = new StringContent("{\"access_token\":\"fixture\"}") };
            var path = request.RequestUri!.AbsolutePath;
            if (request.Method == HttpMethod.Get)
            {
                if (path.EndsWith("/roles/" + role, StringComparison.Ordinal)) return Json(Role());
                if (path.EndsWith("/role-mappings/realm", StringComparison.Ordinal) ||
                    path.EndsWith("/role-mappings/realm/composite", StringComparison.Ordinal))
                {
                    var roles = new List<object>();
                    if (assigned) roles.Add(Role());
                    if (UnexpectedRole) roles.Add(new { id = otherId, name = SystemRoles.SystemAdmin, clientRole = false });
                    return Json(roles);
                }
                Assert.EndsWith("/" + subject, path);
                return Json(new { id = subject, username = WrongMobile ? "09111111111" : "09000000000",
                    enabled, requiredActions = Array.Empty<string>() });
            }
            if (request.Method == HttpMethod.Post && path.EndsWith("/role-mappings/realm", StringComparison.Ordinal))
            {
                Assert.False(enabled);
                using var payload = System.Text.Json.JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
                var item = Assert.Single(payload.RootElement.EnumerateArray());
                Assert.Equal(roleId, item.GetProperty("id").GetString());
                Assert.Equal(role, item.GetProperty("name").GetString());
                RoleAssignments++;
                if (!IgnoreRoleAssignment) assigned = true;
                return new(HttpStatusCode.NoContent);
            }
            if (request.Method == HttpMethod.Post)
            {
                Creates++;
                var body = await request.Content!.ReadAsStringAsync(ct);
                using var json = System.Text.Json.JsonDocument.Parse(body);
                Assert.False(json.RootElement.GetProperty("enabled").GetBoolean());
                Assert.False(json.RootElement.TryGetProperty("credentials", out _));
                Assert.Empty(json.RootElement.GetProperty("requiredActions").EnumerateArray());
                var response = new HttpResponseMessage(HttpStatusCode.Created);
                response.Headers.Location = new Uri("https://fixture.invalid/admin/realms/moon/users/" + subject);
                return response;
            }
            Assert.Equal(HttpMethod.Put, request.Method);
            Assert.EndsWith("/" + subject, request.RequestUri!.AbsolutePath);
            Assert.True(assigned);
            Enables++;
            enabled = true;
            if (Enables == 1) throw new HttpRequestException("fixture: uncertain acknowledgement");
            return new(HttpStatusCode.NoContent);
        }
    }
}
