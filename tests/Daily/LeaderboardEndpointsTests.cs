using System.Net;
using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class LeaderboardEndpointsTests(LocalDbFixture fixture)
{
    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static int _nextDayOffset;

    [Fact]
    public async Task GetLeaderboard_OrdersByElapsedThenSubmittedThenId_NoAuth_NoStore_NoOidLeak()
    {
        DateOnly date = NextDate();
        DateTime baseUtc = ToUtc(date, 10, 0, 0).UtcDateTime;
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, baseUtc);

        string oidA = $"lb-oid-a-{Guid.NewGuid():N}";
        string oidB = $"lb-oid-b-{Guid.NewGuid():N}";
        string oidC = $"lb-oid-c-{Guid.NewGuid():N}";
        string oidD = $"lb-oid-d-{Guid.NewGuid():N}";

        // SQL Server sorts uniqueidentifier by bytes 10..15 first (the trailing 12 hex digits);
        // keep bytes 0..9 identical and vary the last byte so ordering is deterministic.
        Guid idLow = Guid.Parse("aaaaaaaa-aaaa-7aaa-8aaa-000000000001");
        Guid idHigh = Guid.Parse("aaaaaaaa-aaaa-7aaa-8aaa-000000000002");

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oidA, "Alice", baseUtc);
            await UserUpserter.UpsertAsync(db, oidB, "Bob", baseUtc);
            await UserUpserter.UpsertAsync(db, oidC, "Charlie", baseUtc);
            await UserUpserter.UpsertAsync(db, oidD, "Dana", baseUtc);

            // Insert deliberately out of rank order
            db.DailyScores.AddRange(
                MakeScore(idHigh, puzzle.Id, oidD, elapsed: 150, submittedUtc: baseUtc.AddSeconds(160)),
                MakeScore(Guid.NewGuid(), puzzle.Id, oidB, elapsed: 150, submittedUtc: baseUtc.AddSeconds(150)),
                MakeScore(idLow, puzzle.Id, oidC, elapsed: 150, submittedUtc: baseUtc.AddSeconds(160)),
                MakeScore(Guid.NewGuid(), puzzle.Id, oidA, elapsed: 100, submittedUtc: baseUtc.AddSeconds(100)));
            await db.SaveChangesAsync();
        }

        var clock = new TestTimeProvider(ToUtc(date, 12, 0, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient(); // anonymous: no Authorization header

        // Full list
        using var resp = await client.GetAsync($"/api/leaderboard?date={date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.CacheControl?.NoStore);

        string rawJson = await resp.Content.ReadAsStringAsync();

        // Raw JSON must never contain oid/userOid keys or any seeded oid values
        Assert.DoesNotContain(oidA, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(oidB, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(oidC, rawJson, StringComparison.Ordinal);
        Assert.DoesNotContain(oidD, rawJson, StringComparison.Ordinal);

        using JsonDocument doc = JsonDocument.Parse(rawJson);
        JsonElement root = doc.RootElement;
        Assert.Equal(date.ToString("yyyy-MM-dd"), root.GetProperty("date").GetString());
        Assert.Equal(puzzle.Id, root.GetProperty("dailyPuzzleId").GetGuid());
        Assert.Equal("Hard", root.GetProperty("difficulty").GetString());
        Assert.Equal(4, root.GetProperty("totalEntries").GetInt32());

        JsonElement entries = root.GetProperty("entries");
        Assert.Equal(4, entries.GetArrayLength());

        var expectedOrder = new (int Rank, string Name, int Elapsed)[]
        {
            (1, "Alice", 100),
            (2, "Bob", 150),
            (3, "Charlie", 150),
            (4, "Dana", 150)
        };

        for (int i = 0; i < expectedOrder.Length; i++)
        {
            JsonElement entry = entries[i];
            string[] entryProps = entry.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
            Assert.Equal(["displayName", "elapsedSeconds", "rank", "submittedAtUtc"], entryProps);
            Assert.Equal(expectedOrder[i].Rank, entry.GetProperty("rank").GetInt32());
            Assert.Equal(expectedOrder[i].Name, entry.GetProperty("displayName").GetString());
            Assert.Equal(expectedOrder[i].Elapsed, entry.GetProperty("elapsedSeconds").GetInt32());
            Assert.EndsWith("Z", entry.GetProperty("submittedAtUtc").GetString(), StringComparison.Ordinal);
        }

        // limit=2 returns 2 entries while totalEntries stays 4
        using var limitedResp = await client.GetAsync($"/api/leaderboard?date={date:yyyy-MM-dd}&limit=2");
        Assert.Equal(HttpStatusCode.OK, limitedResp.StatusCode);
        Assert.True(limitedResp.Headers.CacheControl?.NoStore);
        using JsonDocument limitedDoc = JsonDocument.Parse(await limitedResp.Content.ReadAsStringAsync());
        Assert.Equal(4, limitedDoc.RootElement.GetProperty("totalEntries").GetInt32());
        JsonElement limitedEntries = limitedDoc.RootElement.GetProperty("entries");
        Assert.Equal(2, limitedEntries.GetArrayLength());
        Assert.Equal("Alice", limitedEntries[0].GetProperty("displayName").GetString());
        Assert.Equal("Bob", limitedEntries[1].GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task GetLeaderboard_NamesStoredBeforeTheRules_AreNotPublished()
    {
        DateOnly date = NextDate();
        DateTime baseUtc = ToUtc(date, 10, 0, 0).UtcDateTime;
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, baseUtc);
        string oidWithOidName = Guid.NewGuid().ToString();
        string oidWithEmailName = Guid.NewGuid().ToString();

        await using (var db = fixture.CreateDbContext())
        {
            db.Users.AddRange(
                new User { Oid = oidWithOidName, DisplayName = oidWithOidName, CreatedAtUtc = baseUtc, LastSeenAtUtc = baseUtc },
                new User { Oid = oidWithEmailName, DisplayName = "eve@example.com", CreatedAtUtc = baseUtc, LastSeenAtUtc = baseUtc });
            db.DailyScores.AddRange(
                MakeScore(Guid.NewGuid(), puzzle.Id, oidWithOidName, elapsed: 100, submittedUtc: baseUtc.AddSeconds(100)),
                MakeScore(Guid.NewGuid(), puzzle.Id, oidWithEmailName, elapsed: 200, submittedUtc: baseUtc.AddSeconds(200)));
            await db.SaveChangesAsync();
        }

        await using var factory = CreateFactory(new TestTimeProvider(ToUtc(date, 12, 0, 0)));
        using var client = factory.CreateClient();
        string rawJson = await client.GetStringAsync($"/api/leaderboard?date={date:yyyy-MM-dd}");

        Assert.DoesNotContain(oidWithOidName, rawJson, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("eve", rawJson, StringComparison.OrdinalIgnoreCase);

        using JsonDocument doc = JsonDocument.Parse(rawJson);
        string[] names = doc.RootElement.GetProperty("entries").EnumerateArray()
            .Select(e => e.GetProperty("displayName").GetString()!).ToArray();
        Assert.Equal([PublicDisplayName.From(null, oidWithOidName), PublicDisplayName.From(null, oidWithEmailName)], names);
    }

    [Theory]
    [InlineData("0")]
    [InlineData("101")]
    [InlineData("abc")]
    public async Task GetLeaderboard_InvalidLimit_Returns400WithNoStore(string badLimit)
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 12, 0, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync($"/api/leaderboard?limit={badLimit}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.True(resp.Headers.CacheControl?.NoStore);

        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("limit", out _));
    }

    [Theory]
    [InlineData("2026-13-01")]
    [InlineData("15-12-2026")]
    [InlineData("abc")]
    public async Task GetLeaderboard_InvalidDate_Returns400WithNoStore(string badDate)
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 12, 0, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync($"/api/leaderboard?date={badDate}");
        Assert.Equal(HttpStatusCode.BadRequest, resp.StatusCode);
        Assert.True(resp.Headers.CacheControl?.NoStore);

        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("date", out _));
    }

    [Fact]
    public async Task GetLeaderboard_NoPuzzleForDate_Returns404WithNoStore()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 12, 0, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync($"/api/leaderboard?date={date:yyyy-MM-dd}");
        Assert.Equal(HttpStatusCode.NotFound, resp.StatusCode);
        Assert.True(resp.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", resp.Content.Headers.ContentType?.MediaType);
    }

    [Fact]
    public async Task GetLeaderboard_NoDateParameter_UsesClockUtcDate()
    {
        DateOnly date = NextDate();
        DateTime baseUtc = ToUtc(date, 10, 0, 0).UtcDateTime;
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, baseUtc);

        var clock = new TestTimeProvider(ToUtc(date, 23, 59, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient();

        using var resp = await client.GetAsync("/api/leaderboard");
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        Assert.True(resp.Headers.CacheControl?.NoStore);

        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        Assert.Equal(date.ToString("yyyy-MM-dd"), doc.RootElement.GetProperty("date").GetString());
        Assert.Equal(puzzle.Id, doc.RootElement.GetProperty("dailyPuzzleId").GetGuid());
        Assert.Equal(0, doc.RootElement.GetProperty("totalEntries").GetInt32());
        Assert.Equal(0, doc.RootElement.GetProperty("entries").GetArrayLength());
    }

    private WebApplicationFactory<Program> CreateFactory(TestTimeProvider clock) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
            });
        });

    private async Task<DailyPuzzle> SeedPuzzleAsync(DateOnly date, DateTime createdAtUtc)
    {
        var puzzle = new DailyPuzzle
        {
            Id = Guid.CreateVersion7(new DateTimeOffset(createdAtUtc)),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = ValidClues,
            Solution = ValidSolution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = createdAtUtc
        };

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        await db.SaveChangesAsync();
        return puzzle;
    }

    private static DailyScore MakeScore(Guid id, Guid puzzleId, string oid, int elapsed, DateTime submittedUtc) =>
        new()
        {
            Id = id,
            GameId = Guid.NewGuid(),
            DailyPuzzleId = puzzleId,
            UserOid = oid,
            ServerElapsedSeconds = elapsed,
            ClientSeconds = elapsed,
            SubmittedAtUtc = submittedUtc,
            VerifiedAtUtc = submittedUtc.AddSeconds(1)
        };

    private static DateOnly NextDate() =>
        new DateOnly(2034, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));

    private static DateTimeOffset ToUtc(DateOnly date, int hour, int minute, int second) =>
        new(date.Year, date.Month, date.Day, hour, minute, second, TimeSpan.Zero);
}
