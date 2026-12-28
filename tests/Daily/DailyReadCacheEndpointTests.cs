using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Data;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class DailyReadCacheEndpointTests(LocalDbFixture fixture)
{
    private const int LeaderboardLoadCommands = 3;

    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static int _nextDayOffset;

    [Fact]
    public async Task Daily_FoundPuzzle_IsLoadedOnceUntilUtcMidnight()
    {
        DateOnly date = NextDate();
        DailyPuzzle first = await SeedPuzzleAsync(date);
        DailyPuzzle second = await SeedPuzzleAsync(date.AddDays(1));
        await using var app = CreateApp(At(date, 0, 5));

        Assert.Equal((first.Id, 1), await app.GetPuzzleIdAsync("/api/daily"));
        Assert.Equal((first.Id, 0), await app.GetPuzzleIdAsync("/api/daily"));

        app.Clock.Advance(new TimeSpan(23, 54, 59));
        Assert.Equal((first.Id, 0), await app.GetPuzzleIdAsync("/api/daily"));

        app.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal((second.Id, 1), await app.GetPuzzleIdAsync("/api/daily"));
        Assert.Equal((second.Id, 0), await app.GetPuzzleIdAsync("/api/daily"));
    }

    [Theory]
    [InlineData("/api/daily")]
    [InlineData("/api/leaderboard")]
    public async Task Today_NotGeneratedYet_IsCachedForFiveSecondsOnly(string path)
    {
        DateOnly date = NextDate();
        await using var app = CreateApp(At(date, 0, 0));

        Assert.Equal((HttpStatusCode.NotFound, 1), await app.GetStatusAsync(path));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);

        app.Clock.Advance(TimeSpan.FromMilliseconds(4999));
        Assert.Equal((HttpStatusCode.NotFound, 0), await app.GetStatusAsync(path));

        app.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(puzzle.Id, (await app.GetPuzzleIdAsync(path)).PuzzleId);
    }

    [Fact]
    public async Task Leaderboard_OneEntryPerDate_SlicesByLimitAndExpiresAfter60Seconds()
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        await SeedScoreAsync(puzzle, "Alice", 100);
        await SeedScoreAsync(puzzle, "Bob", 200);
        await using var app = CreateApp(At(date, 12, 0));
        string dated = $"/api/leaderboard?date={date:yyyy-MM-dd}";

        Assert.Equal(("Alice", 2, LeaderboardLoadCommands), await app.GetLeaderboardAsync("/api/leaderboard?limit=1"));
        Assert.Equal(("Alice,Bob", 2, 0), await app.GetLeaderboardAsync(dated));
        Assert.Equal(("Alice,Bob", 2, 0), await app.GetLeaderboardAsync($"{dated}&limit=100"));

        await SeedScoreAsync(puzzle, "Charlie", 50);
        app.Clock.Advance(TimeSpan.FromMilliseconds(59_999));
        Assert.Equal(("Alice,Bob", 2, 0), await app.GetLeaderboardAsync(dated));

        app.Clock.Advance(TimeSpan.FromMilliseconds(1));
        Assert.Equal(("Charlie,Alice,Bob", 3, LeaderboardLoadCommands), await app.GetLeaderboardAsync(dated));
    }

    [Fact]
    public async Task Leaderboard_UnknownPastDate_IsCached()
    {
        DateOnly date = NextDate();
        await using var app = CreateApp(At(date, 12, 0));
        string path = $"/api/leaderboard?date={date.AddYears(-20):yyyy-MM-dd}";

        Assert.Equal((HttpStatusCode.NotFound, 1), await app.GetStatusAsync(path));
        Assert.Equal((HttpStatusCode.NotFound, 0), await app.GetStatusAsync(path));
    }

    [Fact]
    public async Task Leaderboard_FutureDate_Returns404WithoutSql()
    {
        DateOnly date = NextDate();
        await SeedPuzzleAsync(date.AddDays(1));
        await using var app = CreateApp(At(date, 23, 59));

        using HttpResponseMessage response =
            await app.Client.GetAsync($"/api/leaderboard?date={date.AddDays(1):yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal(0, app.Sql.Count);
        Assert.Equal(0, app.Connections.Attempts);
    }

    [Fact]
    public async Task Leaderboard_BeforeFirstDailyDate_Returns404WithoutSql()
    {
        DateOnly earlier = NextDate();
        DateOnly firstDate = earlier.AddDays(1);
        await SeedPuzzleAsync(earlier);
        DailyPuzzle first = await SeedPuzzleAsync(firstDate);
        await using var app = CreateApp(
            At(firstDate, 12, 0),
            builder => builder.UseSetting("DailyPuzzle:FirstDate", $"{firstDate:yyyy-MM-dd}"));

        using HttpResponseMessage response =
            await app.Client.GetAsync($"/api/leaderboard?date={earlier:yyyy-MM-dd}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Contains("No daily puzzle exists for the requested date.", await response.Content.ReadAsStringAsync());
        Assert.Equal(0, app.Sql.Count);
        Assert.Equal(0, app.Connections.Attempts);
        Assert.Equal(
            (first.Id, LeaderboardLoadCommands),
            await app.GetPuzzleIdAsync($"/api/leaderboard?date={firstDate:yyyy-MM-dd}"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    public async Task Leaderboard_FirstDailyDateNotSet_StillReadsPastDates(string? setting)
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        await using var app = CreateApp(
            At(date.AddDays(1), 12, 0),
            builder => builder.UseSetting("DailyPuzzle:FirstDate", setting));

        Assert.Equal(
            (puzzle.Id, LeaderboardLoadCommands),
            await app.GetPuzzleIdAsync($"/api/leaderboard?date={date:yyyy-MM-dd}"));
    }

    [Theory]
    [InlineData("2026-02-30")]
    [InlineData("01/02/2026")]
    public void FirstDailyDate_Invalid_StopsStartup(string setting)
    {
        using WebApplicationFactory<Program> factory = fixture.Factory.WithWebHostBuilder(
            builder => builder.UseSetting("DailyPuzzle:FirstDate", setting));

        var error = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains("DailyPuzzle:FirstDate", error.Message);
    }

    [Theory]
    [InlineData("/api/leaderboard?limit=0")]
    [InlineData("/api/leaderboard?date=not-a-date")]
    public async Task Leaderboard_InvalidInput_Returns400WithoutSql(string path)
    {
        await using var app = CreateApp(At(NextDate(), 12, 0));

        Assert.Equal((HttpStatusCode.BadRequest, 0), await app.GetStatusAsync(path));
    }

    [Fact]
    public async Task Leaderboard_VerifiedScore_RefreshesOnceDespiteRepeatedPolls()
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        await SeedScoreAsync(puzzle, "Alice", 100);
        await using var app = CreateApp(At(date, 12, 0));
        Assert.Equal(("Alice", 1, LeaderboardLoadCommands), await app.GetLeaderboardAsync("/api/leaderboard"));

        DailyScore bob = await SeedScoreAsync(puzzle, "Bob", 50);
        Assert.Equal(("Alice", 1, 0), await app.GetLeaderboardAsync("/api/leaderboard"));

        Assert.Equal(HttpStatusCode.NotFound, await app.PollStatusAsync(bob.UserOid, Guid.NewGuid()));
        Assert.Equal(("Alice", 1, 0), await app.GetLeaderboardAsync("/api/leaderboard"));

        Assert.Equal(HttpStatusCode.OK, await app.PollStatusAsync(bob.UserOid, bob.GameId));
        Assert.Equal(("Bob,Alice", 2, LeaderboardLoadCommands), await app.GetLeaderboardAsync("/api/leaderboard"));

        for (int i = 0; i < 3; i++)
        {
            Assert.Equal(HttpStatusCode.OK, await app.PollStatusAsync(bob.UserOid, bob.GameId));
            Assert.Equal(("Bob,Alice", 2, 0), await app.GetLeaderboardAsync("/api/leaderboard"));
        }

        DailyScore carol = await SeedScoreAsync(puzzle, "Carol", 25);
        Assert.Equal(HttpStatusCode.OK, await app.PollStatusAsync(carol.UserOid, carol.GameId));
        Assert.Equal(
            ("Carol,Bob,Alice", 3, LeaderboardLoadCommands),
            await app.GetLeaderboardAsync("/api/leaderboard"));
    }

    [Theory]
    [InlineData("/api/daily", 1)]
    [InlineData("/api/leaderboard", LeaderboardLoadCommands)]
    public async Task ConcurrentMisses_RunOneLoad(string path, int expectedCommands)
    {
        const int Callers = 20;
        DateOnly date = NextDate();
        await SeedPuzzleAsync(date);
        await using var app = CreateApp(At(date, 12, 0));
        app.Sql.Block();

        Task<HttpResponseMessage>[] calls = Enumerable.Range(0, Callers)
            .Select(_ => app.Client.GetAsync(path))
            .ToArray();
        await app.Requests.WaitForAsync(Callers);
        app.Sql.Release();

        foreach (HttpResponseMessage response in await Task.WhenAll(calls))
        {
            using (response)
            {
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            }
        }

        Assert.Equal(expectedCommands, app.Sql.Count);
    }

    [Fact]
    public async Task CancelledFirstCaller_DoesNotFailTheOthers()
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        await using var app = CreateApp(At(date, 12, 0));
        app.Sql.Block();

        using var cancellation = new CancellationTokenSource();
        Task<HttpResponseMessage> first = app.Client.GetAsync("/api/daily", cancellation.Token);
        await app.Sql.FirstCommandStarted.WaitAsync(TimeSpan.FromSeconds(10));
        Task<HttpResponseMessage> second = app.Client.GetAsync("/api/daily");
        await app.Requests.WaitForAsync(2);

        await cancellation.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        await app.Requests.WaitForCompletedAsync(1);
        app.Sql.Release();

        using HttpResponseMessage response = await second;
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(1, app.Sql.Count);
        Assert.Equal((puzzle.Id, 0), await app.GetPuzzleIdAsync("/api/daily"));
    }

    [Theory]
    [InlineData("/api/daily")]
    [InlineData("/api/leaderboard")]
    public async Task FailedLoad_IsNotCached(string path)
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        await using var app = CreateApp(At(date, 12, 0));
        app.Sql.FailNext();

        Assert.Equal((HttpStatusCode.InternalServerError, 1), await app.GetStatusAsync(path));
        Assert.Equal(puzzle.Id, (await app.GetPuzzleIdAsync(path)).PuzzleId);
    }

    [Fact]
    public async Task HealthReady_WhenDisabled_Returns404WithoutSql()
    {
        await using var app = CreateApp(
            At(NextDate(), 12, 0),
            builder => builder.UseSetting("Health:ExposeReadiness", "false"));

        Assert.Equal((HttpStatusCode.NotFound, 0), await app.GetStatusAsync("/api/health/ready"));
        Assert.Equal(0, app.Connections.Attempts);
    }

    private TestApp CreateApp(DateTimeOffset nowUtc, Action<IWebHostBuilder>? configure = null)
    {
        var clock = new TestTimeProvider(nowUtc);
        var sql = new SqlCommandCounter();
        var connections = new FailingConnectionInterceptor(failures: 0);
        var requests = new RequestCounter();
        WebApplicationFactory<Program> factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            configure?.Invoke(builder);
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.AddSingleton<IStartupFilter>(requests);
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(sql, connections));
            });
        });
        return new TestApp(factory, clock, sql, connections, requests);
    }

    private async Task<DailyPuzzle> SeedPuzzleAsync(DateOnly date)
    {
        var puzzle = new DailyPuzzle
        {
            Id = Guid.NewGuid(),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = ValidClues,
            Solution = ValidSolution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = At(date, 0, 0).UtcDateTime
        };

        await using AppDbContext db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        await db.SaveChangesAsync();
        return puzzle;
    }

    private async Task<DailyScore> SeedScoreAsync(DailyPuzzle puzzle, string name, int elapsed)
    {
        DateTime submittedAtUtc = At(puzzle.PuzzleDate, 10, 0).UtcDateTime;
        var score = new DailyScore
        {
            Id = Guid.NewGuid(),
            GameId = Guid.NewGuid(),
            DailyPuzzleId = puzzle.Id,
            UserOid = $"cache-{Guid.NewGuid():N}",
            ServerElapsedSeconds = elapsed,
            ClientSeconds = elapsed,
            SubmittedAtUtc = submittedAtUtc,
            VerifiedAtUtc = submittedAtUtc
        };

        await using AppDbContext db = fixture.CreateDbContext();
        await UserUpserter.UpsertAsync(db, score.UserOid, name, submittedAtUtc);
        db.DailyScores.Add(score);
        await db.SaveChangesAsync();
        return score;
    }

    // Two days apart, because some tests also use the following day.
    private static DateOnly NextDate() =>
        new DateOnly(2036, 1, 1).AddDays(2 * Interlocked.Increment(ref _nextDayOffset));

    private static DateTimeOffset At(DateOnly date, int hour, int minute) =>
        new(date.Year, date.Month, date.Day, hour, minute, 0, TimeSpan.Zero);

    private sealed class TestApp(
        WebApplicationFactory<Program> factory,
        TestTimeProvider clock,
        SqlCommandCounter sql,
        FailingConnectionInterceptor connections,
        RequestCounter requests) : IAsyncDisposable
    {
        public HttpClient Client { get; } = factory.CreateClient();
        public TestTimeProvider Clock { get; } = clock;
        public SqlCommandCounter Sql { get; } = sql;
        public FailingConnectionInterceptor Connections { get; } = connections;
        public RequestCounter Requests { get; } = requests;

        public async Task<(HttpStatusCode Status, int SqlCommands)> GetStatusAsync(string path)
        {
            int before = Sql.Count;
            using HttpResponseMessage response = await Client.GetAsync(path);
            return (response.StatusCode, Sql.Count - before);
        }

        public async Task<(Guid PuzzleId, int SqlCommands)> GetPuzzleIdAsync(string path)
        {
            (JsonElement body, int commands) = await GetJsonAsync(path);
            return (body.GetProperty("dailyPuzzleId").GetGuid(), commands);
        }

        public async Task<(string Names, int Total, int SqlCommands)> GetLeaderboardAsync(string path)
        {
            (JsonElement body, int commands) = await GetJsonAsync(path);
            IEnumerable<string?> names = body.GetProperty("entries").EnumerateArray()
                .Select(entry => entry.GetProperty("displayName").GetString());
            return (string.Join(',', names), body.GetProperty("totalEntries").GetInt32(), commands);
        }

        public async Task<HttpStatusCode> PollStatusAsync(string oid, Guid gameId)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, $"/api/daily/status/{gameId}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", $"dev:{oid}:Player");
            using HttpResponseMessage response = await Client.SendAsync(request);
            return response.StatusCode;
        }

        public async ValueTask DisposeAsync()
        {
            Sql.Release();
            Client.Dispose();
            await factory.DisposeAsync();
        }

        private async Task<(JsonElement Body, int SqlCommands)> GetJsonAsync(string path)
        {
            int before = Sql.Count;
            using HttpResponseMessage response = await Client.GetAsync(path);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.True(response.Headers.CacheControl?.NoStore);
            using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
            return (document.RootElement.Clone(), Sql.Count - before);
        }
    }

    private sealed class RequestCounter : IStartupFilter
    {
        private int _started;
        private int _completed;

        public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
        {
            app.Use(async (_, nextMiddleware) =>
            {
                Interlocked.Increment(ref _started);
                try
                {
                    await nextMiddleware();
                }
                finally
                {
                    Interlocked.Increment(ref _completed);
                }
            });
            next(app);
        };

        public Task WaitForAsync(int count) => WaitUntilAsync(() => Volatile.Read(ref _started) >= count);

        public Task WaitForCompletedAsync(int count) => WaitUntilAsync(() => Volatile.Read(ref _completed) >= count);

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            while (!condition())
            {
                await Task.Delay(5, timeout.Token);
            }
        }
    }
}
