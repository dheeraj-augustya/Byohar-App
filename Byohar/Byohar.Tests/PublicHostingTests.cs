using System.Net;
using Byohar.Api.Extensions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace Byohar.Tests;

/// <summary>Running on a public server: which websites may call the API, and whose address counts as the caller's.</summary>
public class PublicHostingTests
{
    private static IConfiguration Config(params (string Key, string Value)[] settings) =>
        new ConfigurationBuilder().AddInMemoryCollection(settings.ToDictionary(s => s.Key, s => (string?)s.Value)).Build();

    [Theory]
    [InlineData("https://shagun.example.in", true)] // the guest website; its setting has a path and a slash
    [InlineData("https://admin.example.in", true)]
    [InlineData("http://localhost:8085", true)]
    [InlineData("http://shagun.example.in", false)] // not https
    [InlineData("https://shagun.example.in.evil.com", false)]
    [InlineData("https://other.example.in", false)]
    [InlineData("null", false)]
    public void OnlyOurWebsitesMayCallTheApi(string origin, bool allowed)
    {
        var origins = PublicHosting.AllowedOrigins(Config(
            ("Invitations:GuestWebUrl", "https://shagun.example.in/app/"), ("Cors:AllowedOrigins:0", "https://admin.example.in")));
        Assert.Equal(allowed, PublicHosting.IsAllowed(origin, origins));
    }

    [Fact]
    public void WithoutSettingsOnlyThisComputerIsAllowed()
    {
        var origins = PublicHosting.AllowedOrigins(Config(("Invitations:GuestWebUrl", "")));
        Assert.Empty(origins);
        Assert.True(PublicHosting.IsAllowed("http://127.0.0.1:4200", origins));
        Assert.False(PublicHosting.IsAllowed("https://shagun.example.in", origins));
    }

    [Theory]
    [InlineData("127.0.0.1", "203.0.113.9")]    // proxy on this machine: trusted
    [InlineData("10.0.0.4", "203.0.113.9")]     // named proxy
    [InlineData("172.16.5.5", "203.0.113.9")]   // named network
    [InlineData("198.51.100.7", "198.51.100.7")] // anyone else can't choose their own address
    public async Task TheCallersAddressComesOnlyFromATrustedProxy(string connection, string expected)
    {
        var options = PublicHosting.ForwardedHeaders(Config(
            ("ForwardedHeaders:KnownProxies:0", "10.0.0.4"), ("ForwardedHeaders:KnownNetworks:0", "172.16.0.0/12")));
        var services = new ServiceCollection().AddLogging().BuildServiceProvider();
        var app = new ApplicationBuilder(services);
        app.UseForwardedHeaders(options);
        string? seen = null;
        app.Run(c => { seen = c.Connection.RemoteIpAddress?.ToString(); return Task.CompletedTask; });

        var http = new DefaultHttpContext { RequestServices = services };
        http.Connection.RemoteIpAddress = IPAddress.Parse(connection);
        http.Request.Headers["X-Forwarded-For"] = "203.0.113.9";
        await app.Build()(http);
        Assert.Equal(expected, seen);
    }
}
