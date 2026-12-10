using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Moon.Platform.Api.Common;
using Moon.Platform.Api.Modules.Identity;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class TrustedProxyHttpsTests
{
    [Theory]
    [InlineData("172.30.88.10", "172.30.88.10", "https", true)]
    [InlineData("172.30.88.10", "::ffff:172.30.88.10", "https", true)]
    [InlineData("172.30.88.10", "172.30.88.11", "https", false)]
    [InlineData("172.30.88.10", "127.0.0.1", "https", false)]
    [InlineData("172.30.88.10", null, "https", false)]
    [InlineData("172.30.88.10", "172.30.88.10", "http", false)]
    [InlineData("172.30.88.10", "172.30.88.10", "http, https", false)]
    [InlineData("172.30.88.10", "172.30.88.10", null, false)]
    [InlineData(null, "172.30.88.10", "https", false)]
    public async Task Only_pinned_gateway_can_restore_https(
        string? configuredProxy, string? peer, string? header, bool expectedHttps)
    {
        using var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseTrustedProxyHttps(configuredProxy);
        app.Run(_ => Task.CompletedTask);

        var context = new DefaultHttpContext { RequestServices = services };
        context.Connection.RemoteIpAddress = peer is null ? null : IPAddress.Parse(peer);
        context.Request.Scheme = "http";
        context.Request.Host = new HostString("moon.example");
        if (header is not null) context.Request.Headers["X-Forwarded-Proto"] = header;
        context.Request.Headers["X-Forwarded-Host"] = "evil.example";
        context.Request.Headers["X-Forwarded-For"] = "203.0.113.1";

        await app.Build()(context);

        Assert.Equal(expectedHttps, context.Request.IsHttps);
        Assert.Equal(expectedHttps, MehradSsoRequestGuard.IsExpectedHttpsOrigin(
            context.Request, new Uri("https://moon.example")));
        Assert.Equal("moon.example", context.Request.Host.Value);
        Assert.Equal(peer is null ? null : IPAddress.Parse(peer), context.Connection.RemoteIpAddress);
    }

    [Theory]
    [InlineData("0.0.0.0")]
    [InlineData("::")]
    [InlineData("172.30.88.0/24")]
    [InlineData("proxy.example")]
    public void Invalid_proxy_configuration_is_rejected(string value)
    {
        using var services = new ServiceCollection().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        Assert.Throws<InvalidOperationException>(() => app.UseTrustedProxyHttps(value));
    }
}
