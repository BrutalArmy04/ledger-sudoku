using System.Net;
using System.Net.Http.Json;
using System.Text.RegularExpressions;
using LedgerSudoku.Core.Contracts;
using Microsoft.AspNetCore.Mvc.Testing;
using Xunit;

namespace LedgerSudoku.Tests;

public sealed partial class HealthEndpointTests(WebApplicationFactory<Program> factory)
    : IClassFixture<WebApplicationFactory<Program>>
{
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

    [GeneratedRegex(@"^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$")]
    private static partial Regex SemVerRegex();

    [GeneratedRegex("^[0-9a-f]{40}$")]
    private static partial Regex GitShaRegex();
}
