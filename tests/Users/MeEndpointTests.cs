using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Auth;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerSudoku.Tests.Users;

public sealed class MeEndpointTests
{
    [Theory]
    [InlineData("true", "Alice", "Alice")]
    [InlineData("TRUE", "Alice", "Alice")]
    [InlineData("true", "  Ana   Maria ", "Ana Maria")]
    [InlineData("true", "alice@example.com", null)]
    [InlineData("true", "alice\uFF20example.com", null)]
    [InlineData("true", FakeEntraTenant.UserId, null)]
    [InlineData("true", "unknown", null)]
    [InlineData("true", null, null)]
    [InlineData("false", "Alice", null)]
    [InlineData(" ", "Alice", null)]
    [InlineData(null, "Alice", null)]
    public async Task GetMe_ReturnsOnlyThePublicNameWithoutUsingSql(
        string? useTokenName, string? tokenName, string? expected)
    {
        using var tenant = new FakeEntraTenant();
        await using var api = tenant.CreateApi(useTokenName: useTokenName);

        // The endpoint would fail here if it asked for a database context.
        await using var apiWithoutSql = api.WithWebHostBuilder(builder => builder.ConfigureTestServices(services =>
            services.AddScoped<AppDbContext>(_ => throw new InvalidOperationException("SQL must not be used."))));
        using HttpClient client = apiWithoutSql.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", tenant.Token(("name", tokenName)));

        using HttpResponseMessage response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using JsonDocument body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        JsonProperty property = Assert.Single(body.RootElement.EnumerateObject());
        Assert.Equal("displayName", property.Name);
        Assert.Equal(expected ?? PublicDisplayName.From(null, FakeEntraTenant.UserId), property.Value.GetString());
    }

    [Fact]
    public async Task GetMe_WithoutToken_Returns401()
    {
        using var tenant = new FakeEntraTenant();
        await using var api = tenant.CreateApi();
        using HttpClient client = api.CreateClient();

        using HttpResponseMessage response = await client.GetAsync("/api/me");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
