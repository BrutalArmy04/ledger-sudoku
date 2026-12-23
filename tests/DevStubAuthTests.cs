using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using LedgerSudoku.Api.Auth;
using LedgerSudoku.Core.Users;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LedgerSudoku.Tests;

public sealed class DevStubAuthTests
{
    private sealed record WhoAmIResponse(
        bool IsAuthenticated,
        string Oid,
        string DisplayName,
        string? IdentityName,
        string? OidClaim,
        string? NameClaim);

    [Fact]
    public async Task ProtectedEndpoint_WithoutAuthorizationHeader_Returns401WithBearerChallenge()
    {
        await using var app = await CreateProtectedTestAppAsync();
        using var client = app.GetTestClient();

        using var response = await client.GetAsync("/test/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
    }

    [Theory]
    [InlineData("Basic dXNlcjpwYXNz")]
    [InlineData("Bearer not-a-dev-token")]
    [InlineData("Bearer dev:")]
    [InlineData("Bearer dev:user-a")]
    [InlineData("Bearer dev::Alice")]
    [InlineData("Bearer dev:user-a:")]
    [InlineData("Bearer dev:user-a:   ")]
    [InlineData("Bearer dev:user a:Alice")]
    [InlineData("Bearer DEV:user-a:Alice")]
    public async Task ProtectedEndpoint_WithMalformedAuthorizationHeader_Returns401(string headerValue)
    {
        await using var app = await CreateProtectedTestAppAsync();
        using var client = app.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/me");
        request.Headers.TryAddWithoutValidation("Authorization", headerValue);

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithOversizedOid_Returns401()
    {
        await using var app = await CreateProtectedTestAppAsync();
        using var client = app.GetTestClient();

        var oversizedOid = new string('a', 65);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"dev:{oversizedOid}:Alice");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ProtectedEndpoint_WithMultipleAuthorizationHeaders_Returns401()
    {
        await using var app = await CreateProtectedTestAppAsync();
        using var client = app.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/me");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer dev:user-a:Alice");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer dev:user-b:Bob");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111111", "Alice")]
    [InlineData("user-b", "Bob: Player 2")]
    public async Task ProtectedEndpoint_WithValidDevBearerToken_ExtractsOidAndDisplayName(
        string expectedOid,
        string expectedDisplayName)
    {
        await using var app = await CreateProtectedTestAppAsync();
        using var client = app.GetTestClient();

        using var request = new HttpRequestMessage(HttpMethod.Get, "/test/me");
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"dev:{expectedOid}:{expectedDisplayName}");

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<WhoAmIResponse>();
        Assert.NotNull(body);
        Assert.True(body.IsAuthenticated);
        Assert.Equal(expectedOid, body.Oid);
        Assert.Equal(expectedDisplayName, body.DisplayName);
        Assert.Equal(expectedDisplayName, body.IdentityName);
        Assert.Equal(expectedOid, body.OidClaim);
        Assert.Equal(expectedDisplayName, body.NameClaim);
    }

    [Fact]
    public async Task ApiStartup_InDevelopmentWithDevStub_RegistersDevStubAndAllowsAnonymousHealth()
    {
        await using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient();

        var schemes = factory.Services.GetRequiredService<IAuthenticationSchemeProvider>();
        var defaultAuth = await schemes.GetDefaultAuthenticateSchemeAsync();
        var defaultChallenge = await schemes.GetDefaultChallengeSchemeAsync();

        Assert.Equal(DevStubAuthenticationHandler.SchemeName, defaultAuth?.Name);
        Assert.Equal(DevStubAuthenticationHandler.SchemeName, defaultChallenge?.Name);

        using var response = await client.GetAsync("/api/health");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public void ApiStartup_WithDevStubOutsideDevelopment_FailsFast(string environmentName)
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(environmentName);
                builder.UseSetting("Auth:Mode", AuthExtensions.DevStubMode);
            });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("DevStub", ex.Message);
        Assert.Contains("Development", ex.Message);
    }

    [Fact]
    public void ApiStartup_InProductionWithEntraMode_FailsFastUntilEntraConfigured()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment(Environments.Production);
                builder.UseSetting("Auth:Mode", AuthExtensions.EntraMode);
            });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("Entra authentication is not configured yet", ex.Message);
    }

    [Fact]
    public void ApiStartup_WithUnsupportedAuthMode_FailsFast()
    {
        using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("Auth:Mode", "UnknownMode");
            });

        Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
    }

    [Fact]
    public void HttpContextCurrentUser_WhenUnauthenticated_ThrowsOnOidAndDisplayName()
    {
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext() };
        var currentUser = new HttpContextCurrentUser(accessor);

        Assert.False(currentUser.IsAuthenticated);
        Assert.Throws<InvalidOperationException>(() => currentUser.Oid);
        Assert.Throws<InvalidOperationException>(() => currentUser.DisplayName);
    }

    [Fact]
    public void HttpContextCurrentUser_WithMappedEntraClaims_ExtractsOidAndDisplayName()
    {
        var identity = new ClaimsIdentity(
            [
                new Claim(LedgerClaimTypes.EntraObjectIdentifier, "22222222-2222-2222-2222-222222222222"),
                new Claim(ClaimTypes.Name, "Carol")
            ],
            authenticationType: "Bearer");

        var accessor = new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        };

        var currentUser = new HttpContextCurrentUser(accessor);

        Assert.True(currentUser.IsAuthenticated);
        Assert.Equal("22222222-2222-2222-2222-222222222222", currentUser.Oid);
        Assert.Equal("Carol", currentUser.DisplayName);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("carol@example.com")]
    public void HttpContextCurrentUser_WithoutPublishableName_NeverReturnsOidOrEmail(string? name)
    {
        const string oid = "22222222-2222-2222-2222-222222222222";
        var identity = new ClaimsIdentity([new Claim(LedgerClaimTypes.Oid, oid)], authenticationType: "Bearer");
        if (name is not null)
        {
            identity.AddClaim(new Claim(LedgerClaimTypes.Name, name));
        }

        var currentUser = new HttpContextCurrentUser(new HttpContextAccessor
        {
            HttpContext = new DefaultHttpContext { User = new ClaimsPrincipal(identity) }
        });

        Assert.Equal(PublicDisplayName.From(null, oid), currentUser.DisplayName);
    }

    private static async Task<WebApplication> CreateProtectedTestAppAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            EnvironmentName = Environments.Development
        });

        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = AuthExtensions.DevStubMode
        });

        builder.Services.AddLedgerAuthentication(builder.Configuration, builder.Environment);

        var app = builder.Build();
        app.UseAuthentication();
        app.UseAuthorization();

        app.MapGet("/test/me", (ICurrentUser currentUser, ClaimsPrincipal principal) =>
            Results.Ok(new WhoAmIResponse(
                IsAuthenticated: currentUser.IsAuthenticated,
                Oid: currentUser.Oid,
                DisplayName: currentUser.DisplayName,
                IdentityName: principal.Identity?.Name,
                OidClaim: principal.FindFirstValue(LedgerClaimTypes.Oid),
                NameClaim: principal.FindFirstValue(LedgerClaimTypes.Name))))
            .RequireAuthorization();

        await app.StartAsync();
        return app;
    }
}
