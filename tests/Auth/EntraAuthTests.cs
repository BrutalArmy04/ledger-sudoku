using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerSudoku.Tests.Auth;

public sealed class ExternalIdAuthTests() : EntraAuthTests(FakeProvider.ExternalId);

public sealed class PersonalAccountAuthTests() : EntraAuthTests(FakeProvider.PersonalAccounts)
{
    // Microsoft signs work accounts with some of the same keys, so the signature alone proves nothing.
    [Theory]
    [InlineData("33333333-3333-4333-8333-333333333333", "33333333-3333-4333-8333-333333333333")]
    [InlineData("33333333-3333-4333-8333-333333333333", "9188040d-6c67-4c5b-b112-36a304b66dad")]
    [InlineData("9188040d-6c67-4c5b-b112-36a304b66dad", "33333333-3333-4333-8333-333333333333")]
    public async Task WorkAccountToken_Returns401(string issuerTenant, string tenantId) =>
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(Tenant.Token(
            ("iss", $"https://login.microsoftonline.com/{issuerTenant}/v2.0"), ("tid", tenantId))));

    // The web app and the API share one registration, so an ID token has the right audience.
    [Fact]
    public async Task IdToken_Returns403() =>
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(Tenant.Token(("scp", null), ("nonce", "n"))));
}

public abstract class EntraAuthTests(FakeProvider provider) : IAsyncLifetime
{
    private const string AuthorityPlaceholder = "{authority}";

    // An invalid limit is refused before the database is used, so 400 means the caller was let in.
    private const string ProtectedPath = "/api/games?limit=0";
    private const HttpStatusCode LetIn = HttpStatusCode.BadRequest;

    private readonly FakeEntraTenant _tenant = new(provider);
    private WebApplicationFactory<Program> _api = null!;
    private HttpClient _client = null!;

    private protected FakeEntraTenant Tenant => _tenant;

    public Task InitializeAsync()
    {
        _api = _tenant.CreateApi();
        _client = _api.CreateClient();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _api.DisposeAsync();
        _tenant.Dispose();
    }

    public static TheoryData<string, object?> RejectedClaims => new()
    {
        { "iss", null },
        { "iss", "https://login.example.test/v2.0" },
        { "iss", AuthorityPlaceholder },
        { "aud", null },
        { "aud", "33333333-3333-4333-8333-333333333333" },
        { "aud", $"api://{FakeEntraTenant.ApiClientId}" },
        { "tid", null },
        { "tid", "33333333-3333-4333-8333-333333333333" },
        { "oid", null },
        { "oid", "" },
        { "oid", "alice" },
        { "oid", "00000000-0000-0000-0000-000000000000" },
        { "exp", null }
    };

    [Fact]
    public async Task ValidToken_IsAccepted() => Assert.Equal(LetIn, await GetAsync(_tenant.Token()));

    [Theory]
    [MemberData(nameof(RejectedClaims))]
    public async Task TokenWithWrongOrMissingClaim_Returns401(string claim, object? value) =>
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(
            _tenant.Token((claim, value is AuthorityPlaceholder ? provider.Authority : value))));

    [Theory]
    [InlineData(-1, LetIn)]
    [InlineData(-3, HttpStatusCode.Unauthorized)]
    public async Task ExpiredToken_IsAcceptedOnlyWithinTheClockSkew(int minutes, HttpStatusCode expected)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        string token = _tenant.Token(
            ("nbf", now.AddHours(-1).ToUnixTimeSeconds()),
            ("exp", now.AddMinutes(minutes).ToUnixTimeSeconds()));

        Assert.Equal(expected, await GetAsync(token));
    }

    [Theory]
    [InlineData(1, LetIn)]
    [InlineData(3, HttpStatusCode.Unauthorized)]
    public async Task FutureToken_IsAcceptedOnlyWithinTheClockSkew(int minutes, HttpStatusCode expected)
    {
        string token = _tenant.Token(("nbf", DateTimeOffset.UtcNow.AddMinutes(minutes).ToUnixTimeSeconds()));

        Assert.Equal(expected, await GetAsync(token));
    }

    [Theory]
    [InlineData("none")]
    [InlineData("HS256")]
    [InlineData("RS512")]
    public async Task TokenWithAnotherAlgorithm_Returns401(string algorithm) =>
        Assert.Equal(
            HttpStatusCode.Unauthorized,
            await GetAsync(_tenant.Sign(_tenant.Claims(), _tenant.PublishedKey, algorithm)));

    [Fact]
    public async Task TokenSignedWithAnotherKey_Returns401()
    {
        using RSA attacker = RSA.Create(2048);

        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(_tenant.Sign(_tenant.Claims(), attacker)));
    }

    [Fact]
    public async Task TokenChangedAfterSigning_Returns401()
    {
        string[] original = _tenant.Token().Split('.');
        string[] other = _tenant.Token(("oid", "7c9e6679-7425-40de-944b-e07fc1f90ae7")).Split('.');

        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync($"{original[0]}.{other[1]}.{original[2]}"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("games.access.read")]
    [InlineData("Games.Access")]
    [InlineData("games.accessx openid")]
    [InlineData("api://22222222-2222-4222-8222-222222222222/games.access")]
    public async Task TokenWithoutTheScope_Returns403(string? scope) =>
        Assert.Equal(HttpStatusCode.Forbidden, await GetAsync(_tenant.Token(("scp", scope))));

    [Fact]
    public async Task ScopeInAnotherClaim_Returns403() =>
        Assert.Equal(
            HttpStatusCode.Forbidden,
            await GetAsync(_tenant.Token(("scp", null), ("roles", FakeEntraTenant.Scope))));

    [Fact]
    public async Task TokenWithSeveralScopes_IsAccepted() =>
        Assert.Equal(LetIn, await GetAsync(_tenant.Token(("scp", $"profile {FakeEntraTenant.Scope} openid"))));

    [Theory]
    [InlineData("/api/games")]
    [InlineData("/api/games/stats")]
    [InlineData("/api/games/7c9e6679-7425-40de-944b-e07fc1f90ae7")]
    [InlineData("/api/daily/status/7c9e6679-7425-40de-944b-e07fc1f90ae7")]
    public async Task ProtectedEndpoint_WithoutToken_Returns401AndNeverContactsTheTenant(string path)
    {
        using HttpResponseMessage response = await _client.GetAsync(path);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains(response.Headers.WwwAuthenticate, h => h.Scheme == "Bearer");
        Assert.Equal(0, _tenant.Requests);
    }

    [Fact]
    public async Task DevStubToken_Returns401() =>
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync("dev:user-a:Alice"));

    [Fact]
    public async Task UnreachableTenant_KeepsHealthUpAndNeverLetsATokenIn()
    {
        _tenant.Unreachable = true;

        using HttpResponseMessage health = await _client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, health.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(_tenant.Token()));
    }

    [Fact]
    public async Task RotatedKey_IsPickedUp()
    {
        Assert.Equal(LetIn, await GetAsync(_tenant.Token()));
        _tenant.RotateKey();

        HttpStatusCode status = default;
        for (int attempt = 0; attempt < 50 && status != LetIn; attempt++)
        {
            status = await GetAsync(_tenant.Token());
            await Task.Delay(100);
        }

        Assert.Equal(LetIn, status);
    }

    private protected async Task<HttpStatusCode> GetAsync(string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, ProtectedPath);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        using HttpResponseMessage response = await _client.SendAsync(request);
        return response.StatusCode;
    }
}
