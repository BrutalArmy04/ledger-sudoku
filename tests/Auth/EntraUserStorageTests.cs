using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Auth;

[Collection(LocalDbCollection.Name)]
public sealed class EntraUserStorageTests(LocalDbFixture fixture)
{
    [Theory]
    [InlineData("Alice", true)]
    [InlineData("alice@example.com", false)]
    [InlineData("unknown", false)]
    [InlineData(null, false)]
    public async Task PostGame_StoresTheOidInOneSpellingAndOnlyAPublicName(string? tokenName, bool nameIsKept)
    {
        string oid = Guid.NewGuid().ToString("D");
        using var tenant = new FakeEntraTenant();
        await using var api = tenant.CreateApi(fixture.ConnectionString, useTokenName: "true");
        using HttpClient client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue(
            "Bearer", tenant.Token(("oid", oid.ToUpperInvariant()), ("name", tokenName)));

        DateTimeOffset finishedAtUtc = DateTimeOffset.UtcNow.AddMinutes(-1);
        using HttpResponseMessage response = await client.PostAsJsonAsync("/api/games", new
        {
            id = Guid.NewGuid(),
            difficulty = "Hard",
            result = "Won",
            startedAtUtc = finishedAtUtc.AddMinutes(-5),
            finishedAtUtc,
            seconds = 300,
            mistakes = 0,
            hintsUsed = 0
        });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        await using var db = fixture.CreateDbContext();
        var user = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
        Assert.Equal(oid, user.Oid);
        Assert.Equal(nameIsKept ? tokenName : PublicDisplayName.From(null, oid), user.DisplayName);
    }
}
