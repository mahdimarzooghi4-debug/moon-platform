using Microsoft.EntityFrameworkCore;
using Moon.Platform.Api.Common.Auditing;
using Moon.Platform.Api.Infrastructure.Persistence;
using Moon.Platform.Api.Modules.Identity;
using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectCoverTests
{
    [Fact]
    public async Task Invalid_cover_payloads_fail_closed()
    {
        Assert.False((await ProjectCover.PrepareAsync(new("image/png","not base64"),default)).Valid);
        Assert.False((await ProjectCover.PrepareAsync(new("image/svg+xml","YWJj"),default)).Valid);
        Assert.False((await ProjectCover.PrepareAsync(new("image/png","YWJj",true),default)).Valid);
        Assert.True((await ProjectCover.PrepareAsync(new(Remove:true),default)).Valid);
        Assert.False(ProjectCover.Matches(null,[1,2,3]));
        Assert.False(ProjectCover.Matches(ProjectCover.Digest([1,2,3]),[1,2,4]));
    }

    [Fact]
    public async Task Cover_digest_changes_plan_fingerprint_without_changing_historical_algorithm()
    {
        var project=Guid.NewGuid();
        var version=Guid.NewGuid();
        var first=new ProjectVersion {Id=version,ProjectId=project,VersionNumber=1,Title="Title",Description="Description"};
        var second=new ProjectVersion {Id=version,ProjectId=project,VersionNumber=1,Title="Title",Description="Description",CoverImageDigest=ProjectCover.Digest([1,2,3])};
        Assert.NotEqual(ProjectPlanFingerprint.Compute(first),ProjectPlanFingerprint.Compute(second));
        using var surface=SkiaSharp.SKSurface.Create(new SkiaSharp.SKImageInfo(16,16));
        surface.Canvas.Clear(SkiaSharp.SKColors.Red);
        using var image=surface.Snapshot();
        using var png=image.Encode(SkiaSharp.SKEncodedImageFormat.Png,100);
        var prepared=await ProjectCover.PrepareAsync(new("image/png",Convert.ToBase64String(png.ToArray())),default);
        Assert.True(prepared.Valid);
        Assert.NotNull(prepared.Data);
        Assert.True(ProjectCover.Matches(ProjectCover.Digest(prepared.Data!),prepared.Data));
    }
}
