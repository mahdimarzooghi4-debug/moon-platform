using System.Net;
using Microsoft.AspNetCore.Http;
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
    public async Task ProviderRejectionNeverCreatesVerifiableChallenge()
    {
        var project=await ProjectAsync();var fake=new FakeSms(false);var config=Config();
        await using var db=Db();
        Assert.Equal(503,Status(await GuestCheckoutMobileEndpoints.SendAsync(project,new("09123456789"),Context(),db,config,fake,default)));
        var id=await db.Database.SqlQuery<Guid>($"SELECT \"Id\" AS \"Value\" FROM moon.guest_checkout_mobile_challenges").SingleAsync();
        Assert.Equal(400,Status(await GuestCheckoutMobileEndpoints.VerifyAsync(project,new(id,"09123456789",fake.Code!),Context(),db,config,default)));
    }
}
