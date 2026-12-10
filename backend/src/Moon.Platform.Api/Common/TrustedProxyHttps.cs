using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.HttpOverrides;

namespace Moon.Platform.Api.Common;

/// <summary>Recognize TLS terminated at the explicitly configured gateway only.
/// Never replace Host or client IP with forwarded values.</summary>
public static class TrustedProxyHttps
{
    public static IApplicationBuilder UseTrustedProxyHttps(
        this IApplicationBuilder app, string? trustedProxyIp)
    {
        if (string.IsNullOrWhiteSpace(trustedProxyIp))
            return app;
        if (!IPAddress.TryParse(trustedProxyIp, out var proxy) ||
            proxy.Equals(IPAddress.Any) || proxy.Equals(IPAddress.IPv6Any))
            throw new InvalidOperationException("ReverseProxy:TrustedProxyIp must be a specific IP address.");

        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = ForwardedHeaders.XForwardedProto,
            ForwardLimit = 1
        };
        options.KnownIPNetworks.Clear();
        options.KnownProxies.Clear();
        options.KnownProxies.Add(proxy);

        // Require an actual peer address and a single exact HTTPS header.
        // Never allow null peers, ambiguous header chains, or a broad subnet.
        app.UseWhen(context =>
        {
            var peer = context.Connection.RemoteIpAddress;
            var proto = context.Request.Headers["X-Forwarded-Proto"];
            return peer is not null &&
                peer.MapToIPv6().Equals(proxy.MapToIPv6()) &&
                proto.Count == 1 && string.Equals(proto[0], "https", StringComparison.Ordinal);
        }, branch => branch.UseForwardedHeaders(options));
        return app;
    }
}
