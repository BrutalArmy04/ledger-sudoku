using System.Net;
using LedgerSudoku.Api.Cors;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerSudoku.Tests.Cors;

public sealed class CorsTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string AllowedOrigin = "http://localhost:5173";
    private const string ForeignOrigin = "http://evil.example";

    [Fact]
    public async Task PreflightOptions_OnGamesFromAllowedOrigin_Returns2xxWithCorsHeaders()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/games");
        request.Headers.Add("Origin", AllowedOrigin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        Assert.True(
            (int)response.StatusCode is >= 200 and < 300,
            $"Expected 2xx preflight status, got {(int)response.StatusCode} ({response.StatusCode}).");

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOrigins));
        Assert.Equal([AllowedOrigin], allowOrigins.ToArray());

        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Headers", out var allowHeaders));
        string[] parsedHeaders = allowHeaders
            .SelectMany(v => v.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            .Select(h => h.ToLowerInvariant())
            .ToArray();
        Assert.Contains("authorization", parsedHeaders);
        Assert.Contains("content-type", parsedHeaders);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Fact]
    public async Task PreflightOptions_OnGamesFromForeignOrigin_DoesNotReturnAllowOrigin()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Options, "/api/games");
        request.Headers.Add("Origin", ForeignOrigin);
        request.Headers.Add("Access-Control-Request-Method", "POST");
        request.Headers.Add("Access-Control-Request-Headers", "authorization,content-type");

        using var response = await client.SendAsync(request);

        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task GetHealth_WithAllowedOrigin_ReturnsAllowOriginHeader()
    {
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
        request.Headers.Add("Origin", AllowedOrigin);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.TryGetValues("Access-Control-Allow-Origin", out var allowOrigins));
        Assert.Equal([AllowedOrigin], allowOrigins.ToArray());
    }

    [Fact]
    public void AddLedgerCors_WhenConfigMissing_ReturnsFalseAndRegistersNothing()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder().Build();

        bool registered = services.AddLedgerCors(config);

        Assert.False(registered);
        Assert.Empty(services);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ICorsService));
    }

    [Fact]
    public void AddLedgerCors_WhenOriginsEmpty_ReturnsFalseAndRegistersNothing()
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins"] = ""
            })
            .Build();

        bool registered = services.AddLedgerCors(config);

        Assert.False(registered);
        Assert.Empty(services);
        Assert.DoesNotContain(services, d => d.ServiceType == typeof(ICorsService));
    }

    [Theory]
    [InlineData("localhost:5173")]
    [InlineData("http://x/path")]
    [InlineData("http://x/")]
    [InlineData("ftp://example.com")]
    [InlineData("https://example.com?a=1")]
    [InlineData("https://example.com#frag")]
    [InlineData("")]
    public void AddLedgerCors_WithInvalidOrigin_ThrowsNamingConfigKey(string invalidOrigin)
    {
        var services = new ServiceCollection();
        var config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Cors:AllowedOrigins:0"] = invalidOrigin
            })
            .Build();

        var ex = Assert.Throws<InvalidOperationException>(() => services.AddLedgerCors(config));

        Assert.Contains(CorsRegistration.AllowedOriginsConfigKey, ex.Message, StringComparison.Ordinal);
    }
}
