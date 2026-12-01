using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Npgsql;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class TestPostgresDatabaseSafetyTests
{
    [Fact]
    public void AllocatedDatabaseNeverUsesConfiguredNameAndNeverSharesAnInstance()
    {
        const string input = "Host=localhost;Database=moon;Username=fixture;Password=fixture";
        var first = new NpgsqlConnectionStringBuilder(TestPostgresDatabase.CreateConnectionString(input));
        var second = new NpgsqlConnectionStringBuilder(TestPostgresDatabase.CreateConnectionString(input));
        Assert.StartsWith("moon_test_", first.Database);
        Assert.StartsWith("moon_test_", second.Database);
        Assert.NotEqual("moon", first.Database);
        Assert.NotEqual(first.Database, second.Database);
        Assert.False(first.Pooling);
        Assert.Throws<InvalidOperationException>(()=>TestPostgresDatabase.CreateConnectionString(
            "Host=example.invalid;Database=moon;Username=fixture;Password=fixture"));
    }

    [Fact]
    public async Task RefusesCleanupOfConfiguredDatabaseWithoutConnecting()
    {
        await using var db = new MoonDbContext(new DbContextOptionsBuilder<MoonDbContext>()
            .UseNpgsql("Host=localhost;Port=1;Database=moon;Username=fixture;Password=fixture").Options);
        await Assert.ThrowsAsync<InvalidOperationException>(()=>TestPostgresDatabase.DeleteAsync(db));
    }
}
