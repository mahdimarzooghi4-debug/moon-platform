using System.Security.Cryptography;
using System.Text;
using Moon.Platform.Api.Modules.Execution;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ReportArtifactStoreTests : IDisposable
{
    private readonly string root = Path.Combine(Path.GetTempPath(), "moon-report-" + Guid.NewGuid().ToString("N"));
    private static readonly byte[] Body = Encoding.UTF8.GetBytes("report artifact test bytes");
    private static ReportArtifactKey Key() => new(
        new ReportIdentity(Guid.NewGuid(), Guid.NewGuid(), new string('a', 64), 1),
        Guid.NewGuid(), ReportArtifactKind.PrivateReport, Convert.ToHexStringLower(SHA256.HashData(Body)));

    [Fact]
    public async Task ConcurrentIdenticalWritesAreImmutableAndReopenable()
    {
        var key = Key();
        var store = new LocalReportArtifactStore(root);
        await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => store.PutAsync(key, Body)));
        Assert.Equal(Body, await new LocalReportArtifactStore(root).ReadVerifiedAsync(key));
        Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task WrongBytesAndTamperingFailWithoutOverwrite()
    {
        var key = Key();
        var store = new LocalReportArtifactStore(root);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.PutAsync(key, new byte[] { 1 }));
        Assert.False(Directory.Exists(root));
        await store.PutAsync(key, Body);
        var path = Assert.Single(Directory.GetFiles(root, "*", SearchOption.AllDirectories));
        await File.WriteAllTextAsync(path, "tampered");
        await Assert.ThrowsAsync<InvalidDataException>(() => store.ReadVerifiedAsync(key));
        await Assert.ThrowsAsync<InvalidDataException>(() => store.PutAsync(key, Body));
        Assert.Equal("tampered", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public async Task NamespaceBindsExactProjectVersionPlanScopeReportAndRepresentation()
    {
        var key = Key();
        var store = new LocalReportArtifactStore(root);
        await store.PutAsync(key, Body);
        var otherKeys = new[]
        {
            key with { Identity = key.Identity with { ProjectId = Guid.NewGuid() } },
            key with { Identity = key.Identity with { ApprovedVersionId = Guid.NewGuid() } },
            key with { Identity = key.Identity with { PlanDigest = new string('b', 64) } },
            key with { Identity = key.Identity with { StageSequence = null } },
            key with { ReportId = Guid.NewGuid() },
            key with { Kind = ReportArtifactKind.PublicRepresentation }
        };
        foreach (var other in otherKeys)
            await Assert.ThrowsAnyAsync<IOException>(() => store.ReadVerifiedAsync(other));
        var representation = otherKeys[^1];
        await store.PutAsync(representation, Body);
        Assert.Equal(Body, await store.ReadVerifiedAsync(representation));
        Assert.Equal(2, Directory.GetFiles(root, "*", SearchOption.AllDirectories).Length);
    }

    [Fact]
    public async Task InvalidIdentityAndCancelledWriteDoNotCreateStorage()
    {
        var key = Key();
        var store = new LocalReportArtifactStore(root);
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync(key with { Digest = "../invalid" }, Body));
        await Assert.ThrowsAsync<ArgumentException>(() => store.PutAsync(key with { Kind = (ReportArtifactKind)99 }, Body));
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => store.PutAsync(key, Body, cancellation.Token));
        Assert.False(Directory.Exists(root));
    }

    public void Dispose()
    {
        if (Directory.Exists(root)) Directory.Delete(root, recursive: true);
    }
}
