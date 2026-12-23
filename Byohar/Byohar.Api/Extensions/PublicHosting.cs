using System.Net;
using Microsoft.AspNetCore.HttpOverrides;

namespace Byohar.Api.Extensions;

/// <summary>What changes when the API runs on a public server: which websites may call it, and who the caller is.</summary>
public static class PublicHosting
{
    /// <summary>
    /// Websites allowed to call the API from a browser: the guest website (Invitations:GuestWebUrl) and
    /// anything in Cors:AllowedOrigins (such as the admin panel). Loopback is always allowed, for development.
    /// </summary>
    public static HashSet<string> AllowedOrigins(IConfiguration config)
    {
        var configured = config.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
        return configured.Append(config["Invitations:GuestWebUrl"])
            .Select(ToOrigin).OfType<string>()
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
    }

    public static bool IsAllowed(string origin, IReadOnlySet<string> allowed) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) &&
        uri.Scheme is "http" or "https" &&
        (uri.IsLoopback || allowed.Contains(uri.GetLeftPart(UriPartial.Authority)));

    /// <summary>"https://shagun.example.in/some/path/" becomes "https://shagun.example.in", as browsers send it.</summary>
    private static string? ToOrigin(string? address) =>
        Uri.TryCreate(address?.Trim(), UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https"
            ? uri.GetLeftPart(UriPartial.Authority)
            : null;

    /// <summary>
    /// Behind a proxy or load balancer every request seems to come from the proxy, so all users would share
    /// one rate limit. The proxy's X-Forwarded-For names the real caller, but anyone can send that header, so
    /// it counts only when it comes from a trusted proxy: this machine (the default), or the addresses in
    /// ForwardedHeaders:KnownProxies ("10.0.0.4") and ForwardedHeaders:KnownNetworks ("10.0.0.0/8").
    /// </summary>
    public static ForwardedHeadersOptions ForwardedHeaders(IConfiguration config)
    {
        var options = new ForwardedHeadersOptions
        {
            ForwardedHeaders = Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedFor
                | Microsoft.AspNetCore.HttpOverrides.ForwardedHeaders.XForwardedProto,
        };
        foreach (var proxy in config.GetSection("ForwardedHeaders:KnownProxies").Get<string[]>() ?? [])
            options.KnownProxies.Add(IPAddress.Parse(proxy));
        foreach (var network in config.GetSection("ForwardedHeaders:KnownNetworks").Get<string[]>() ?? [])
            options.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network));
        return options;
    }
}
