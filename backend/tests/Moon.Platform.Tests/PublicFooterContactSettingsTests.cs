using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Support;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class PublicFooterContactSettingsTests : IAsyncLifetime
{
    private readonly string connection=TestPostgresDatabase.CreateConnectionString();
    private MoonDbContext Db()=>new(new DbContextOptionsBuilder<MoonDbContext>().UseNpgsql(connection).Options);
    public async Task InitializeAsync(){await using var db=Db();await db.Database.MigrateAsync();}
    public async Task DisposeAsync(){await using var db=Db();await TestPostgresDatabase.DeleteAsync(db);}

    [Fact]
    public void ValidationAllowsHttpAndHttpsSocialLinksAndBoundedPublicContactValues()
    {
        var valid=new UpdatePublicFooterContactSettings(1,"۰۲۱-۶۶۴۸۵۳۷۴","info@mahcsr.ir",
            "تهران، خیابان انقلاب","https://instagram.com/mah","https://linkedin.com/company/mah",
            "https://t.me/mah","http://ble.ir/mah");
        Assert.True(FooterContactSettingsValidation.TryNormalize(valid,out var normalized));
        Assert.Equal("info@mahcsr.ir",normalized.Email);
        Assert.Equal("http://ble.ir/mah",normalized.BaleUrl);
        Assert.False(FooterContactSettingsValidation.TryNormalize(valid with{Email="not-an-email"},out _));
        Assert.False(FooterContactSettingsValidation.TryNormalize(valid with{InstagramUrl="javascript:alert(1)"},out _));
        Assert.False(FooterContactSettingsValidation.TryNormalize(valid with{BaleUrl="ftp://ble.ir/mah"},out _));
        Assert.False(FooterContactSettingsValidation.TryNormalize(valid with{Revision=0},out _));
        Assert.False(FooterContactSettingsValidation.TryNormalize(valid with{Address=new string('x',501)},out _));
    }

    [Fact]
    public async Task MigrationSeedsExistingFooterValuesAndRevisionRejectsStaleUpdates()
    {
        await using var db=Db();
        var value=await db.PublicFooterContactSettings.SingleAsync();
        Assert.Equal(1,value.Id);Assert.Equal("021-66485374",value.Phone);
        Assert.Equal("info@mahcsr.ir",value.Email);
        Assert.Equal("تهران، خیابان انقلاب، خیابان رازی، کوچه شهبازیان، پلاک ۲۲",value.Address);
        Assert.Equal(1,value.Revision);
        await using var staleDb=Db();
        var stale=await staleDb.PublicFooterContactSettings.SingleAsync();
        value.Phone="021-11111111";value.Revision++;value.UpdatedAtUtc=DateTimeOffset.UtcNow;
        await db.SaveChangesAsync();
        stale.Email="changed@example.org";stale.Revision++;stale.UpdatedAtUtc=DateTimeOffset.UtcNow;
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(()=>staleDb.SaveChangesAsync());
    }
}
