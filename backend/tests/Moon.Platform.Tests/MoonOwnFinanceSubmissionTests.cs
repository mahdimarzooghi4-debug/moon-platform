using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.AdminManagement;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class MoonOwnFinanceSubmissionTests : IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}
    private static ClaimsPrincipal Caller(string subject,string role=SystemRoles.SystemAdmin)
        =>new(new ClaimsIdentity([new Claim("sub",subject),new Claim("roles",role)],"fixture"));
    private static OwnFinanceSubmission Submission()=>new(Guid.NewGuid(),"FUND_INVESTMENT","12345678901234567890.01",
        "IRR","2026-11-29","external-counterparty","external-reference","evidence-ref",null,null);
    [Fact]
    public async Task ScopeReplayConcurrencyAndReadRemainDocumentaryOnly()
    {
        await using var db=Db();
        var principal=new AppUser{ExternalSubject="own-finance-principal"};
        var other=new AppUser{ExternalSubject="own-finance-other"};
        db.Users.AddRange(principal,other);await db.SaveChangesAsync();
        await PrincipalAcceptanceFixture.AcceptAsync(db,"moon",null,principal);
        var cmd=Submission();
        async Task<IResult> Record(ClaimsPrincipal who,OwnFinanceSubmission s,string domain="fund")
        {
            await using var writer=Db();return await MoonOwnFinanceEndpoints.RecordAsync(domain,s,who,new DefaultHttpContext(),writer,default);
        }
        int? Code(IResult result)=>Assert.IsAssignableFrom<IStatusCodeHttpResult>(result).StatusCode;
        var caller=Caller(principal.ExternalSubject);
        Assert.IsType<Microsoft.AspNetCore.Http.HttpResults.ForbidHttpResult>(await Record(Caller(other.ExternalSubject),cmd));
        Assert.Equal(400,Code(await Record(caller,cmd,"revenues")));
        Assert.Equal(400,Code(await Record(caller,cmd with{Amount="0.00"})));
        Assert.Equal(400,Code(await Record(caller,cmd with{EvidenceRef=""})));
        var results=await Task.WhenAll(Record(caller,cmd),Record(caller,cmd with{CommandId=Guid.NewGuid()}));
        Assert.Single(results,x=>Code(x)==200);Assert.Single(results,x=>Code(x)==409);
        var entry=Assert.IsType<OwnFinanceEntry>(Assert.IsAssignableFrom<IValueHttpResult>(results.Single(x=>Code(x)==200)).Value);
        Assert.Equal("submitted_unverified",entry.Status);
        Assert.Equal(cmd.Amount,entry.Submission.Amount);
        Assert.Equal(200,Code(await Record(caller,entry.Submission)));
        Assert.Equal(409,Code(await Record(caller,entry.Submission with{Amount="9"})));
        Assert.Equal(409,Code(await Record(caller,cmd with{CommandId=Guid.NewGuid(),Category="MOON_REVENUE_FROM_FUND"},"revenues")));
        await using var reader=Db();
        var page=await MoonOwnFinanceEndpoints.ReadAsync("fund",1,caller,new DefaultHttpContext(),reader,default);
        var payload=Assert.IsType<OwnFinancePage>(Assert.IsAssignableFrom<IValueHttpResult>(page).Value);
        Assert.True(payload.CanRecord);Assert.Equal(entry.Id,Assert.Single(payload.Items).Id);
        Assert.Single(await db.AuditEvents.AsNoTracking().Where(x=>x.SubjectType=="moon_own_finance_submission").ToListAsync());
        Assert.Empty(await db.LedgerJournals.ToListAsync());
    }
    [Fact]
    public void CategoryAndAmountBoundariesDoNotCalculateRevenue()
    {
        var s=Submission();
        Assert.True(MoonOwnFinanceEndpoints.Valid("fund",s));
        Assert.False(MoonOwnFinanceEndpoints.Valid("fund",s with{Category="FUND_CAPITAL_FROM_EMDAD"}));
        Assert.False(MoonOwnFinanceEndpoints.Valid("fund",s with{Amount="1e3"}));
        Assert.False(MoonOwnFinanceEndpoints.Valid("fund",s with{OccurredOn="2026-02-30"}));
        Assert.False(MoonOwnFinanceEndpoints.Valid("revenues",s with{Category="MOON_REVENUE_STARTUP"}));
        Assert.True(MoonOwnFinanceEndpoints.Valid("revenues",s with{Category="MOON_REVENUE_STARTUP",ProjectId=Guid.NewGuid()}));
        Assert.False(PrincipalCapabilityBoundary.IsDelegable("organization","finance.own.record"));
    }
}
