using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Tests.Fixtures;
using Xunit;

namespace LedgerSudoku.Tests;

[Collection(LocalDbCollection.Name)]
public sealed class GameStatsTests(LocalDbFixture fixture)
{
    private static readonly JsonSerializerOptions FixtureJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record StatsParityFixture(IReadOnlyList<StatsParityScenario> Scenarios);

    private sealed record StatsParityScenario(
        string Name,
        IReadOnlyList<CreateGameRequest> Games,
        GameStatsResponse Expected);

    public static TheoryData<string, IReadOnlyList<CreateGameRequest>, GameStatsResponse> ParityScenarios()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "stats-parity", "games.json");
        var json = File.ReadAllText(path);
        var data = JsonSerializer.Deserialize<StatsParityFixture>(json, FixtureJsonOptions)
            ?? throw new InvalidOperationException($"Failed to load stats parity fixture from '{path}'.");

        var theory = new TheoryData<string, IReadOnlyList<CreateGameRequest>, GameStatsResponse>();
        foreach (var scenario in data.Scenarios)
        {
            theory.Add(scenario.Name, scenario.Games, scenario.Expected);
        }

        return theory;
    }

    [Fact]
    public async Task GetStats_WithoutAuth_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.GetAsync("/api/games/stats");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Theory]
    [MemberData(nameof(ParityScenarios))]
    public async Task GetStats_MatchesSharedParityFixtureWithClientStatsJs(
        string scenarioName,
        IReadOnlyList<CreateGameRequest> games,
        GameStatsResponse expected)
    {
        var oid = $"user-parity-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, $"Parity-{scenarioName}");

        // Post games in fixture order (including the scrambled out-of-order scenario),
        // assigning fresh unique GUIDs per run so the test is repeatable.
        foreach (var game in games)
        {
            var req = game with { Id = Guid.NewGuid() };
            using var postResp = await client.PostAsJsonAsync("/api/games", req);
            Assert.Equal(HttpStatusCode.Created, postResp.StatusCode);
        }

        using var statsResp = await client.GetAsync("/api/games/stats");
        Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);

        var actual = await statsResp.Content.ReadFromJsonAsync<GameStatsResponse>();
        Assert.NotNull(actual);
        Assert.Equal(expected.GamesPlayed, actual.GamesPlayed);
        Assert.Equal(expected.GamesWon, actual.GamesWon);
        Assert.Equal(expected.CurrentStreak, actual.CurrentStreak);
        Assert.Equal(expected.BestStreak, actual.BestStreak);
        Assert.Equal(expected.BestTimes, actual.BestTimes);
        Assert.Equal(expected.Completions, actual.Completions);
    }

    [Fact]
    public async Task GetStats_ExcludesDailyGamesFromCountsBestTimesAndStreaks()
    {
        var oid = $"user-classic-only-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "ClassicPlayer");

        var baseStart = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        var classicWin = new CreateGameRequest(
            Id: Guid.NewGuid(),
            Difficulty: "Hard",
            Result: GameConstants.ResultWon,
            StartedAtUtc: baseStart,
            FinishedAtUtc: baseStart.AddSeconds(300),
            Seconds: 300,
            Mistakes: 0,
            HintsUsed: 0);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/games", classicWin)).StatusCode);

        // Insert daily games directly (as M4's processor will):
        // 1) a faster Hard daily win (should NOT beat the classic 300s best time or increment completions/streak)
        // 2) a later daily abandon (should NOT reset the classic streak)
        var dailyPuzzleId1 = Guid.NewGuid();
        var dailyPuzzleId2 = Guid.NewGuid();
        await using (var db = fixture.CreateDbContext())
        {
            db.DailyPuzzles.AddRange(
                new DailyPuzzle
                {
                    Id = dailyPuzzleId1,
                    PuzzleDate = new DateOnly(2025, 1, 1),
                    Difficulty = "Hard",
                    Clues = "070015004000009010004362900300500271000000000200000300007106000013040096600050000",
                    Solution = "972815634836479512154362987369584271781623459245791368497136825513248796628957143",
                    ClueCount = 28,
                    BlobArchivePath = "daily-archive/2025/01/2025-01-01.json",
                    CreatedAtUtc = baseStart.UtcDateTime
                },
                new DailyPuzzle
                {
                    Id = dailyPuzzleId2,
                    PuzzleDate = new DateOnly(2025, 1, 2),
                    Difficulty = "Hard",
                    Clues = "906000120205000097740000000001003700000010300000025800180300005000050001079800003",
                    Solution = "936574128215638497748192536451983762827416359693725814182349675364257981579861243",
                    ClueCount = 28,
                    BlobArchivePath = "daily-archive/2025/01/2025-01-02.json",
                    CreatedAtUtc = baseStart.UtcDateTime
                });
            db.Games.AddRange(
                new Game
                {
                    Id = Guid.NewGuid(),
                    UserOid = oid,
                    Difficulty = "Hard",
                    Result = GameConstants.ResultWon,
                    StartedAtUtc = baseStart.AddMinutes(10).UtcDateTime,
                    FinishedAtUtc = baseStart.AddMinutes(11).UtcDateTime,
                    Seconds = 60,
                    Mistakes = 0,
                    HintsUsed = 0,
                    DailyPuzzleId = dailyPuzzleId1,
                    ReceivedAtUtc = DateTime.UtcNow
                },
                new Game
                {
                    Id = Guid.NewGuid(),
                    UserOid = oid,
                    Difficulty = "Hard",
                    Result = GameConstants.ResultAbandoned,
                    StartedAtUtc = baseStart.AddMinutes(20).UtcDateTime,
                    FinishedAtUtc = baseStart.AddMinutes(21).UtcDateTime,
                    Seconds = 45,
                    Mistakes = 1,
                    HintsUsed = 0,
                    DailyPuzzleId = dailyPuzzleId2,
                    ReceivedAtUtc = DateTime.UtcNow
                });
            await db.SaveChangesAsync();
        }

        using var statsResp = await client.GetAsync("/api/games/stats");
        Assert.Equal(HttpStatusCode.OK, statsResp.StatusCode);

        var stats = await statsResp.Content.ReadFromJsonAsync<GameStatsResponse>();
        Assert.NotNull(stats);
        Assert.Equal(1, stats.GamesPlayed);
        Assert.Equal(1, stats.GamesWon);
        Assert.Equal(1, stats.CurrentStreak);
        Assert.Equal(1, stats.BestStreak);
        Assert.Equal(new Dictionary<string, int> { ["Hard"] = 300 }, stats.BestTimes);
        Assert.Equal(new Dictionary<string, int> { ["Hard"] = 1 }, stats.Completions);
    }

    [Fact]
    public async Task GetStats_IsIsolatedByCallerOid()
    {
        var oidA = $"user-stats-a-{Guid.NewGuid():N}";
        var oidB = $"user-stats-b-{Guid.NewGuid():N}";
        using var clientA = fixture.CreateAuthenticatedClient(oidA, "Alice");
        using var clientB = fixture.CreateAuthenticatedClient(oidB, "Bob");

        var start = new DateTimeOffset(2026, 12, 10, 12, 0, 0, TimeSpan.Zero);
        var gameA = new CreateGameRequest(
            Guid.NewGuid(), "Easy", GameConstants.ResultWon, start, start.AddSeconds(111), 111, 0, 0);
        var gameB = new CreateGameRequest(
            Guid.NewGuid(), "Master", GameConstants.ResultWon, start, start.AddSeconds(999), 999, 0, 0);

        Assert.Equal(HttpStatusCode.Created, (await clientA.PostAsJsonAsync("/api/games", gameA)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await clientB.PostAsJsonAsync("/api/games", gameB)).StatusCode);

        var statsA = await clientA.GetFromJsonAsync<GameStatsResponse>("/api/games/stats");
        Assert.NotNull(statsA);
        Assert.Equal(1, statsA.GamesPlayed);
        Assert.Equal(1, statsA.GamesWon);
        Assert.Equal(new Dictionary<string, int> { ["Easy"] = 111 }, statsA.BestTimes);
        Assert.Equal(new Dictionary<string, int> { ["Easy"] = 1 }, statsA.Completions);
    }
}
