using System.Net;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Integrations.Sms;
using Moon.Platform.Api.Modules.Funding;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class GuestCheckoutMobileTests : IAsyncLifetime
{
    private readonly string connection = TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db() => new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private static IConfiguration Config(bool enabled=true)=>new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>
    {
        ["ExternalServices:Sms:Provider"]="SmsIr", ["ExternalServices:Sms:ApiKey"]="fixture-only",
        ["ExternalServices:Sms:GuestCheckoutEnabled"]=enabled?"true":"false",
        ["ExternalServices:Sms:GuestCheckoutHmacKey"]=Convert.ToBase64String(new byte[32]),
        ["ExternalServices:Sms:LoginTemplateId"]="123456", ["ExternalServices:Sms:LoginCodeParameter"]="FixtureCode"
    }).Build();
    private static DefaultHttpContext Context()=>new(){Connection={RemoteIpAddress=IPAddress.Loopback}};
    private sealed class FakeSms(bool accepted=true):ISmsProvider
    {
        public string? Code {get;private set;}
        public int Calls {get;private set;}
        public Task<SmsSendResult> SendOtpAsync(string destination,string template,IReadOnlyDictionary<string,string> tokens,CancellationToken ct=default)
        {
            Assert.Equal("09123456789",destination);Assert.Equal("123456",template);
            Assert.Single(tokens);Code=tokens["FixtureCode"];Calls++;
            return Task.FromResult(new SmsSendResult(accepted,"fixture",null,accepted?null:"fixture_failed"));
        }
    }
    private async Task<Guid> ProjectAsync()
    {
        await using var db=Db();
        var owner=new Organization{Name="Fixture startup "+Guid.NewGuid(),Type="startup"};
        var recipient=new Organization{Name="Fixture organization "+Guid.NewGuid(),Type="supervisor"};
        db.Organizations.AddRange(owner,recipient);
        var now=DateTimeOffset.UtcNow;
        var p=new Project{OrganizationId=owner.Id,CreatedBySubject="fixture",Status=ProjectStatuses.Published,
            ApprovedAtUtc=now,PublishedAtUtc=now,PublishedBySubject="fixture"};
        db.Projects.Add(p);
        db.ProjectVersions.Add(new ProjectVersion{ProjectId=p.Id,VersionNumber=1,Title="Fixture",CreatedBySubject="fixture",
            IsLocked=true,LockedAtUtc=now,FundingTargetMinor=1000000,FundingTargetCurrency="IRR"});
        await db.SaveChangesAsync();
        db.ProjectReceivingOrganizations.Add(new ProjectReceivingOrganization{ProjectId=p.Id,RegisteredOrganizationId=recipient.Id,
            ReviewedVersionNumber=1,SelectedBySubject="fixture",CorrelationId=Guid.NewGuid().ToString("D")});
        await db.SaveChangesAsync();
        return p.Id;
    }
    private static int? Status(IResult result)=>Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;

    [Fact]
    public async Task ReusesLoginTemplateAndRequiresAcceptedSendExactProjectMobileAndSingleUse()
    {
        var project=await ProjectAsync();var other=await ProjectAsync();var fake=new FakeSms();
        var config=Config();var ct=CancellationToken.None;
        await using var first=Db();
        var disabled=await GuestCheckoutMobileEndpoints.SendAsync(project,new("09123456789"),Context(),first,Config(false),fake,ct);
        Assert.Equal(503,Status(disabled));Assert.Equal(0,fake.Calls);
        var result=await GuestCheckoutMobileEndpoints.SendAsync(project,new("09123456789"),Context(),first,config,fake,ct);
        Assert.Equal(200,Status(result));
        var challenge=Assert.IsType<GuestCheckoutMobileEndpoints.SentChallenge>(Assert.IsAssignableFrom<IValueHttpResult>(result).Value);
        Assert.NotNull(fake.Code);Assert.Equal(1,fake.Calls);
        await using var second=Db();
        Assert.Equal(429,Status(await GuestCheckoutMobileEndpoints.SendAsync(project,new("09123456789"),Context(),second,config,fake,ct)));
        async Task<int?> Verify(Guid p,string mobile,string code)
        {
            await using var db=Db();
            return Status(await GuestCheckoutMobileEndpoints.VerifyAsync(p,new(challenge.ChallengeId,mobile,code),Context(),db,config,ct));
        }
        Assert.Equal(400,await Verify(other,"09123456789",fake.Code!));
        Assert.Equal(400,await Verify(project,"09123456780",fake.Code!));
        var wrong=fake.Code=="000000"?"111111":"000000";
        Assert.Equal(400,await Verify(project,"09123456789",wrong));
        var outcomes=await Task.WhenAll(Verify(project,"09123456789",fake.Code!),Verify(project,"09123456789",fake.Code!));
        Assert.Single(outcomes,x=>x==204);Assert.Single(outcomes,x=>x==400);
        Assert.Equal(400,await Verify(project,"09123456789",fake.Code!));
        Assert.Empty(await second.Users.ToListAsync());
        Assert.Empty(await second.DirectContributionReservations.ToListAsync());
    }
    [Fact]
    public async Task Mehrad_hint_never_verifies_without_sms_and_explicit_origin()
    {
        var project = await ProjectAsync();
        var config = Config();
        var merchant = Guid.NewGuid();
        config["MehradSso:GuestMobileHandoffEnabled"] = "true";
        config["MehradSso:PublicCatalogProbeOnly"] = "true";
        config["MehradSso:Environment"] = "Staging";
        config["MehradSso:MerchantId"] = merchant.ToString("D");
        config["MehradSso:ClientSecret"] = "fixture-only";
        config["MehradSso:PublicOrigin"] = "https://moon.example";
        var protection = new EphemeralDataProtectionProvider();
        using var services = new ServiceCollection().AddSingleton<IDataProtectionProvider>(protection).BuildServiceProvider();
        var value = protection.CreateProtector("Moon.Mehrad.GuestMobile.Unverified.v1",
            merchant.ToString("D"), "https://moon.example", "Staging").ToTimeLimitedDataProtector()
            .Protect("09123456789", DateTimeOffset.UtcNow.AddMinutes(2));
        DefaultHttpContext Request(bool explicitAction = true, string? overrideCookie = null)
        {
            var context = Context();
            context.RequestServices = services;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("moon.example");
            context.Request.Headers.Cookie = MehradGuestMobileHandoff.CookieName + "=" + (overrideCookie ?? value);
            if (explicitAction)
            {
                context.Request.Headers.Origin = "https://moon.example";
                context.Request.Headers[MehradSsoEndpoints.ConfirmationHeaderName] = "guest-mobile-otp";
            }
            return context;
        }
        var fake = new FakeSms();
        await using var db = Db();
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.SendAsync(project, new(null, true), Request(false), db, config, fake, default)));
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.SendAsync(project, new(null, true), Request(overrideCookie: "tampered"), db, config, fake, default)));
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.SendAsync(project, new("09123456789", true), Request(), db, config, fake, default)));
        Assert.Equal(0, fake.Calls);
        var send = await GuestCheckoutMobileEndpoints.SendAsync(project, new(null, true), Request(), db, config, fake, default);
        Assert.Equal(200, Status(send));
        var challenge = Assert.IsType<GuestCheckoutMobileEndpoints.SentChallenge>(Assert.IsAssignableFrom<IValueHttpResult>(send).Value);
        Assert.Equal(1, fake.Calls);
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,
            new(challenge.ChallengeId, null, fake.Code!, true), Request(false), db, config, default)));
        var wrong = fake.Code == "000000" ? "111111" : "000000";
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,
            new(challenge.ChallengeId, null, wrong, true), Request(), db, config, default)));
        Assert.Equal(204, Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,
            new(challenge.ChallengeId, null, fake.Code!, true), Request(), db, config, default)));
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,
            new(challenge.ChallengeId, null, fake.Code!, true), Request(), db, config, default)));
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.DirectContributionReservations.ToListAsync());
    }

    [Fact]
    public async Task Provider_contact_only_is_available_without_sms_but_never_an_otp_proof()
    {
        var project = await ProjectAsync();
        var config = Config(false);
        var merchant = Guid.NewGuid();
        config["MehradSso:GuestMobileHandoffEnabled"] = "true";
        config["MehradSso:ProviderVerifiedContactOnly"] = "true";
        config["MehradSso:PublicCatalogProbeOnly"] = "true";
        config["MehradSso:Environment"] = "Staging";
        config["MehradSso:MerchantId"] = merchant.ToString("D");
        config["MehradSso:ClientSecret"] = "fixture-only";
        config["MehradSso:PublicOrigin"] = "https://moon.example";
        var protection = new EphemeralDataProtectionProvider();
        using var services = new ServiceCollection().AddSingleton<IDataProtectionProvider>(protection).BuildServiceProvider();
        string Protect(string purpose, DateTimeOffset expires) => protection.CreateProtector(purpose,
            merchant.ToString("D"), "https://moon.example", "Staging").ToTimeLimitedDataProtector()
            .Protect("09123456789", expires);
        var valid = Protect("Moon.Mehrad.GuestMobile.ProviderContactOnly.v1", DateTimeOffset.UtcNow.AddMinutes(2));
        DefaultHttpContext Request(string? cookie)
        {
            var context = Context();
            context.RequestServices = services;
            context.Request.Scheme = "https";
            context.Request.Host = new HostString("moon.example");
            context.Request.Headers.Origin = "https://moon.example";
            context.Request.Headers[MehradSsoEndpoints.ConfirmationHeaderName] = "guest-mobile-otp";
            if (cookie is not null)
                context.Request.Headers.Cookie = MehradGuestMobileHandoff.CookieName + "=" + cookie;
            return context;
        }
        await using var db = Db();
        async Task<string> StatusBody(Guid p, string? cookie)
        {
            var response = await GuestCheckoutMobileEndpoints.StatusAsync(p, Request(cookie), db, config, default);
            return System.Text.Json.JsonSerializer.Serialize(Assert.IsAssignableFrom<IValueHttpResult>(response).Value);
        }
        var body = await StatusBody(project, valid);
        using (var json = System.Text.Json.JsonDocument.Parse(body))
        {
            Assert.True(json.RootElement.GetProperty("mehradProviderContactAvailable").GetBoolean());
            Assert.False(json.RootElement.GetProperty("available").GetBoolean());
            Assert.False(json.RootElement.GetProperty("mehradMobileAvailable").GetBoolean());
        }
        Assert.DoesNotContain("09123456789", body);
        Assert.DoesNotContain("verified", body, StringComparison.OrdinalIgnoreCase);
        foreach (var bad in new string?[] { null, "tampered",
            Protect("Moon.Mehrad.GuestMobile.Unverified.v1", DateTimeOffset.UtcNow.AddMinutes(2)),
            Protect("Moon.Mehrad.GuestMobile.ProviderContactOnly.v1", DateTimeOffset.UtcNow.AddMinutes(-1)) })
        {
            using var json = System.Text.Json.JsonDocument.Parse(await StatusBody(project, bad));
            Assert.False(json.RootElement.GetProperty("mehradProviderContactAvailable").GetBoolean());
        }
        using (var json = System.Text.Json.JsonDocument.Parse(await StatusBody(Guid.NewGuid(), valid)))
            Assert.False(json.RootElement.GetProperty("mehradProviderContactAvailable").GetBoolean());
        config["ExternalServices:Sms:GuestCheckoutEnabled"] = "true";
        var sms = new FakeSms();
        Assert.Null(MehradGuestMobileHandoff.Read(Request(valid), config, explicitAction: true));
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.SendAsync(project, new(null, true), Request(valid), db, config, sms, default)));
        Assert.Equal(400, Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,
            new(Guid.NewGuid(), null, "123456", true), Request(valid), db, config, default)));
        Assert.Equal(0, sms.Calls);
        Assert.Equal(0L, await db.Database.SqlQuery<long>($"SELECT count(*) AS \"Value\" FROM moon.guest_checkout_mobile_challenges").SingleAsync());
        Assert.Empty(await db.Users.ToListAsync());
        Assert.Empty(await db.DirectContributionReservations.ToListAsync());
    }

    [Fact]
    public async Task ProviderRejectionNeverCreatesVerifiableChallenge()
    {
        var project=await ProjectAsync();var fake=new FakeSms(false);var config=Config();
        await using var db=Db();
        Assert.Equal(503,Status(await GuestCheckoutMobileEndpoints.SendAsync(project,new("09123456789"),Context(),db,config,fake,default)));
        var id=await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM moon.guest_checkout_mobile_challenges").SingleAsync();
        Assert.Equal(400,Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,new(id,"09123456789",fake.Code!),Context(),db,config,default)));
    }
}
