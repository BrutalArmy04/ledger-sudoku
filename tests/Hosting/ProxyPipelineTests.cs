using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Extensions;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LedgerSudoku.Tests.Hosting;

// Runs the real Program. The auth and messaging guards see Development while services are registered.
// Only the built app reports Production, so the Production HTTP pipeline runs with every guard unchanged.
[Collection(LocalDbCollection.Name)]
public sealed class ProxyPipelineTests(LocalDbFixture fixture)
{
    private const string Host = "api.example.test";
    private const string HttpsPort = "443";
    private static readonly IPAddress IngressAddress = IPAddress.Parse("10.10.0.7");

    [Theory]
    [InlineData(null)]
    [InlineData(HttpsPort)]
    public async Task ForwardedHttps_NoRedirectAndHstsPresent(string? httpsPort)
    {
        await using var app = CreateApp(Environments.Production, httpsPort);

        using HttpResponseMessage response = await app.GetHealthAsync(("X-Forwarded-Proto", "https"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.Contains("Strict-Transport-Security"));
        Assert.Equal("https", app.Seen.Scheme);

        var health = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.Equal(Environments.Production, health!.Environment);
    }

    [Fact]
    public async Task ProbeWithoutForwardedHeader_Returns200WithoutRedirect()
    {
        await using var app = CreateApp(Environments.Production, httpsPort: null);

        using HttpResponseMessage response = await app.GetHealthAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Null(response.Headers.Location);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task ForwardedHttp_WithoutHttpsPort_IsServedWithoutHsts()
    {
        await using var app = CreateApp(Environments.Production, httpsPort: null);

        using HttpResponseMessage response = await app.GetHealthAsync(("X-Forwarded-Proto", "http"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.False(response.Headers.Contains("Strict-Transport-Security"));
    }

    [Fact]
    public async Task ForwardedHttp_WithHttpsPort_RedirectsOnceToHttps()
    {
        await using var app = CreateApp(Environments.Production, HttpsPort);

        using HttpResponseMessage first = await app.GetHealthAsync(("X-Forwarded-Proto", "http"));
        using HttpResponseMessage second = await app.GetHealthAsync(("X-Forwarded-Proto", "https"));

        Assert.Equal(HttpStatusCode.TemporaryRedirect, first.StatusCode);
        Assert.Equal($"https://{Host}/api/health", first.Headers.Location?.ToString());
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
    }

    [Fact]
    public async Task SpoofedForwardedHost_DoesNotChangeRedirectTarget()
    {
        await using var app = CreateApp(Environments.Production, HttpsPort);

        using HttpResponseMessage response = await app.GetHealthAsync(
            ("X-Forwarded-Proto", "http"),
            ("X-Forwarded-Host", "evil.example"));

        Assert.Equal(HttpStatusCode.TemporaryRedirect, response.StatusCode);
        Assert.Equal($"https://{Host}/api/health", response.Headers.Location?.ToString());
    }

    [Fact]
    public async Task SpoofedHostAndClientIp_AreIgnored()
    {
        await using var app = CreateApp(Environments.Production, HttpsPort);

        using HttpResponseMessage response = await app.GetHealthAsync(
            ("X-Forwarded-Proto", "https"),
            ("X-Forwarded-Host", "evil.example"),
            ("X-Forwarded-For", "203.0.113.9"));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal($"https://{Host}/api/health", app.Seen.Url);
        Assert.Equal(IngressAddress, app.Seen.RemoteIp);
    }

    [Fact]
    public async Task SpoofedForwardedHost_DoesNotChangeCreatedLocation()
    {
        await using var app = CreateApp(Environments.Production, HttpsPort);
        Guid gameId = Guid.NewGuid();
        DateTimeOffset finishedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/games")
        {
            Content = JsonContent.Create(new
            {
                id = gameId,
                difficulty = "Hard",
                result = "Won",
                startedAtUtc = finishedAtUtc.AddMinutes(-5),
                finishedAtUtc,
                seconds = 300,
                mistakes = 0,
                hintsUsed = 0
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"dev:proxy-{gameId:N}:Proxy");
        request.Headers.Add("X-Forwarded-Proto", "https");
        request.Headers.Add("X-Forwarded-Host", "evil.example");

        using HttpResponseMessage response = await app.Client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.Equal($"/api/games/{gameId}", response.Headers.Location?.OriginalString);
    }

    [Fact]
    public async Task Development_IgnoresForwardedHeadersAndNeverRedirects()
    {
        await using var app = CreateApp(Environments.Development, HttpsPort);

        using HttpResponseMessage plain = await app.GetHealthAsync();
        using HttpResponseMessage forwarded = await app.GetHealthAsync(("X-Forwarded-Proto", "https"));

        Assert.Equal(HttpStatusCode.OK, plain.StatusCode);
        Assert.Equal(HttpStatusCode.OK, forwarded.StatusCode);
        Assert.False(forwarded.Headers.Contains("Strict-Transport-Security"));
        Assert.Equal("http", app.Seen.Scheme);
    }

    private TestApp CreateApp(string pipelineEnvironment, string? httpsPort)
    {
        var seen = new SeenRequest();
        WebApplicationFactory<Program> factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            if (httpsPort is not null)
            {
                builder.UseSetting("https_port", httpsPort);
            }

            builder.ConfigureTestServices(services =>
            {
                services.AddSingleton<IStartupFilter>(new IngressFilter(seen));

                var original = (IWebHostEnvironment)services
                    .Last(d => d.ServiceType == typeof(IWebHostEnvironment)).ImplementationInstance!;
                var environment = new PipelineEnvironment(original, pipelineEnvironment);
                services.RemoveAll<IWebHostEnvironment>();
                services.RemoveAll<IHostEnvironment>();
                services.AddSingleton<IWebHostEnvironment>(environment);
                services.AddSingleton<IHostEnvironment>(environment);
            });
        });

        return new TestApp(factory, seen);
    }

    private sealed class TestApp(WebApplicationFactory<Program> factory, SeenRequest seen) : IAsyncDisposable
    {
        public SeenRequest Seen { get; } = seen;

        public HttpClient Client { get; } = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = false,
            BaseAddress = new Uri($"http://{Host}")
        });

        public async Task<HttpResponseMessage> GetHealthAsync(params (string Name, string Value)[] headers)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/api/health");
            foreach ((string name, string value) in headers)
            {
                request.Headers.Add(name, value);
            }

            return await Client.SendAsync(request);
        }

        public async ValueTask DisposeAsync()
        {
            Client.Dispose();
            await factory.DisposeAsync();
        }
    }

    private sealed class SeenRequest
    {
        public string? Scheme { get; set; }
        public string? Url { get; set; }
        public IPAddress? RemoteIp { get; set; }
    }

    // Stands in for the ingress: a non-loopback peer, so the default loopback-only trust is not enough.
    private sealed class IngressFilter(SeenRequest seen) : IStartupFilter
    {
        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (context, nextMiddleware) =>
            {
                context.Connection.RemoteIpAddress = IngressAddress;
                await nextMiddleware(context);
                seen.Scheme = context.Request.Scheme;
                seen.Url = context.Request.GetEncodedUrl();
                seen.RemoteIp = context.Connection.RemoteIpAddress;
            });
            next(app);
        };
    }

    private sealed class PipelineEnvironment(IWebHostEnvironment original, string name) : IWebHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = original.ApplicationName;
        public string ContentRootPath { get; set; } = original.ContentRootPath;
        public IFileProvider ContentRootFileProvider { get; set; } = original.ContentRootFileProvider;
        public string WebRootPath { get; set; } = original.WebRootPath;
        public IFileProvider WebRootFileProvider { get; set; } = original.WebRootFileProvider;
    }
}
