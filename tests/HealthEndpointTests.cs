using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerSudoku.Tests;

public sealed partial class HealthEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private const string UnreachableConnectionString =
        "Server=(localdb)\\NonExistentLedgerSudokuInstance;Database=LedgerSudokuTest;Trusted_Connection=True;Encrypt=False;Connect Timeout=2";

    [Fact]
    public async Task GetHealth_ReturnsHealthyMetadataWithGitCommit()
    {
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<HealthResponse>();
        Assert.NotNull(body);
        Assert.Equal("healthy", body.Status);
        Assert.Matches(SemVerRegex(), body.Version);
        Assert.Matches(GitShaRegex(), body.Commit);
        Assert.False(string.IsNullOrWhiteSpace(body.Environment));
    }

    [Fact]
    public async Task GetHealth_WithUnreachableDatabase_RemainsDbFreeAndReturns200()
    {
        await using var brokenDbFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:DefaultConnection", UnreachableConnectionString);
            });

        using var client = brokenDbFactory.CreateClient();
        using var response = await client.GetAsync("/api/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task GetHealthReady_WithUnreachableDatabase_Returns503WithoutLeakingDetails()
    {
        await using var brokenDbFactory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:DefaultConnection", UnreachableConnectionString);
            });

        using var client = brokenDbFactory.CreateClient();
        using var response = await client.GetAsync("/api/health/ready");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);

        var rawBody = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("NonExistentLedgerSudokuInstance", rawBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("SqlException", rawBody, StringComparison.OrdinalIgnoreCase);

        var body = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        Assert.NotNull(body);
        Assert.Equal("unhealthy", body.Status);
        Assert.Equal("unavailable", body.Checks["sql"]);
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemVerRegex();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex GitShaRegex();
}

[Collection(LocalDbCollection.Name)]
public sealed class HealthReadinessTests(LocalDbFixture fixture)
{
    [Fact]
    public async Task GetHealthReady_WithReachableLocalDb_Returns200Ready()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.GetAsync("/api/health/ready");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var body = await response.Content.ReadFromJsonAsync<ReadinessResponse>();
        Assert.NotNull(body);
        Assert.Equal("ready", body.Status);
        Assert.Equal("ok", body.Checks["sql"]);
    }
}
