using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Infrastructure.Persistence;
using Npgsql;

namespace Moon.Platform.Tests;

// Explicit opt-in to a disposable LOCAL test server. Never use the database
// selected in TEST_POSTGRES itself; each test instance owns a new database.
internal static class TestPostgresDatabase
{
    private static readonly ConcurrentDictionary<string, byte> Owned = new();

    internal static string CreateConnectionString()
    {
        var configured = Environment.GetEnvironmentVariable("TEST_POSTGRES");
        if (string.IsNullOrWhiteSpace(configured))
            throw new InvalidOperationException("Set TEST_POSTGRES to an explicit disposable local PostgreSQL test server.");
        return CreateConnectionString(configured);
    }

    internal static string CreateConnectionString(string configured)
    {
        var builder = new NpgsqlConnectionStringBuilder(configured);
        if (builder.Host is not ("localhost" or "127.0.0.1" or "::1"))
            throw new InvalidOperationException("PostgreSQL integration tests require a loopback test server.");
        var name = "moon_test_" + Guid.NewGuid().ToString("N");
        if (string.Equals(builder.Database, name, StringComparison.OrdinalIgnoreCase) || !Owned.TryAdd(name, 0))
            throw new InvalidOperationException("Could not allocate a unique test database.");
        builder.Database = name;
        builder.Pooling = false;
        return builder.ConnectionString;
    }

    internal static async Task DeleteAsync(MoonDbContext db)
    {
        var database = db.Database.GetDbConnection().Database;
        if (!database.StartsWith("moon_test_", StringComparison.Ordinal) || !Owned.ContainsKey(database))
            throw new InvalidOperationException("Refusing to delete a database not allocated by this test process.");
        await db.Database.EnsureDeletedAsync();
        Owned.TryRemove(database, out _);
    }
}
