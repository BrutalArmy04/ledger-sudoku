using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Tests.Data;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class DailyStartTimeTests(LocalDbFixture fixture)
{
    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static readonly TimeSpan SqlWait = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan HangGuard = TimeSpan.FromSeconds(15);

    private static int _nextDayOffset;

    [Fact]
    public async Task Start_SlowFirstSqlCall_StartsTheClockAfterTheWait()
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        var clock = new TestTimeProvider(At(date, new TimeSpan(0, 10, 0, 5, 789)));
        await using var factory = CreateFactory(clock, AdvanceOnFirstCommand(clock));
        string oid = $"slow-{Guid.NewGuid():N}";
        using var client = CreateAuthedClient(factory, oid);
        DateTime afterWait = At(date, new TimeSpan(10, 1, 5)).UtcDateTime;

        StartResult first = await StartAsync(client);
        clock.Advance(TimeSpan.FromMinutes(3));
        StartResult repeated = await StartAsync(client);

        Assert.Equal(puzzle.Id, first.DailyPuzzleId);
        Assert.Equal(afterWait, first.StartedAtUtc);
        Assert.Equal(afterWait.AddHours(24), first.ExpiresAtUtc);
        Assert.Equal(first, repeated);
        Assert.Equal(afterWait, await SingleStoredStartAsync(puzzle.Id, oid));
    }

    [Fact]
    public async Task Start_InsertAfterUtcMidnight_KeepsTheRequestedPuzzleAndCanBeVerified()
    {
        DateOnly date = NextDate();
        DateOnly nextDate = NextDate();
        DailyPuzzle requested = await SeedPuzzleAsync(date);
        DailyPuzzle nextDay = await SeedPuzzleAsync(nextDate);
        var clock = new TestTimeProvider(At(date, new TimeSpan(23, 59, 30)));
        await using var factory = CreateFactory(clock, AdvanceOnFirstCommand(clock));
        string oid = $"midnight-{Guid.NewGuid():N}";
        using var client = CreateAuthedClient(factory, oid);
        DateTime afterMidnight = At(nextDate, new TimeSpan(0, 0, 30)).UtcDateTime;

        StartResult start = await StartAsync(client);

        Assert.Equal(requested.Id, start.DailyPuzzleId);
        Assert.Equal(date.ToString("yyyy-MM-dd"), start.Date);
        Assert.Equal(afterMidnight, start.StartedAtUtc);
        Assert.Equal(afterMidnight, await SingleStoredStartAsync(requested.Id, oid));

        clock.Advance(TimeSpan.FromSeconds(145));
        Guid gameId = Guid.NewGuid();
        using var submit = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId,
            dailyPuzzleId = start.DailyPuzzleId,
            token = start.Token,
            submittedGrid = ValidSolution,
            clientSeconds = 140
        });
        Assert.Equal(HttpStatusCode.Accepted, submit.StatusCode);

        JsonElement status = await client.GetFromJsonAsync<JsonElement>($"/api/daily/status/{gameId}");
        Assert.Equal("verified", status.GetProperty("status").GetString());
        Assert.Equal(145, status.GetProperty("serverElapsedSeconds").GetInt32());

        JsonElement board = await client.GetFromJsonAsync<JsonElement>($"/api/leaderboard?date={date:yyyy-MM-dd}");
        JsonElement entry = Assert.Single(board.GetProperty("entries").EnumerateArray());
        Assert.Equal(145, entry.GetProperty("elapsedSeconds").GetInt32());

        StartResult later = await StartAsync(client);
        Assert.Equal(nextDay.Id, later.DailyPuzzleId);
        Assert.False(later.Completed);
    }

    [Fact]
    public async Task Start_TwoConcurrentFirstCalls_StoreOneRowAndReturnTheSameToken()
    {
        DateOnly date = NextDate();
        DailyPuzzle puzzle = await SeedPuzzleAsync(date);
        var clock = new TestTimeProvider(At(date, new TimeSpan(10, 0, 0)));
        var race = new AttemptInsertRace(clock);
        await using var factory = CreateFactory(clock, new SqlCommandHook(race.BeforeCommandAsync));
        string oid = $"race-{Guid.NewGuid():N}";
        using var client = CreateAuthedClient(factory, oid);

        StartResult[] results = await Task.WhenAll(StartAsync(client), StartAsync(client));

        Assert.Equal(2, race.Inserts);
        Assert.Equal(results[0], results[1]);
        Assert.Equal(results[0].StartedAtUtc, await SingleStoredStartAsync(puzzle.Id, oid));
    }

    // Both requests see no attempt and both insert, with start times 7 s apart.
    private sealed class AttemptInsertRace(TestTimeProvider clock)
    {
        private readonly TaskCompletionSource _firstInsert = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _secondInsert = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _reads;
        private int _inserts;

        public int Inserts => Volatile.Read(ref _inserts);

        public async Task BeforeCommandAsync(string sql)
        {
            if (sql.Contains("INSERT INTO [DailyAttempts]", StringComparison.Ordinal))
            {
                if (Interlocked.Increment(ref _inserts) == 1)
                {
                    clock.Advance(TimeSpan.FromSeconds(7));
                    _firstInsert.SetResult();
                    await _secondInsert.Task.WaitAsync(HangGuard);
                }
                else
                {
                    _secondInsert.TrySetResult();
                }
            }
            else if (sql.Contains("FROM [DailyAttempts]", StringComparison.Ordinal)
                && Interlocked.Increment(ref _reads) == 2)
            {
                await _firstInsert.Task.WaitAsync(HangGuard);
            }
        }
    }

    private sealed record StartResult(
        Guid DailyPuzzleId,
        string Date,
        DateTime StartedAtUtc,
        DateTime ExpiresAtUtc,
        string Token,
        bool Completed);

    private static SqlCommandHook AdvanceOnFirstCommand(TestTimeProvider clock)
    {
        int commands = 0;
        return new SqlCommandHook(_ =>
        {
            if (Interlocked.Increment(ref commands) == 1)
            {
                clock.Advance(SqlWait);
            }

            return Task.CompletedTask;
        });
    }

    private WebApplicationFactory<Program> CreateFactory(TestTimeProvider clock, SqlCommandHook hook) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.ConfigureDbContext<AppDbContext>(options => options.AddInterceptors(hook));
            });
        });

    private static HttpClient CreateAuthedClient(WebApplicationFactory<Program> factory, string oid)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", $"dev:{oid}:Player");
        return client;
    }

    private static async Task<StartResult> StartAsync(HttpClient client)
    {
        using var response = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<StartResult>())!;
    }

    private async Task<DateTime> SingleStoredStartAsync(Guid puzzleId, string oid)
    {
        await using var db = fixture.CreateDbContext();
        DailyAttempt attempt = Assert.Single(await db.DailyAttempts
            .AsNoTracking()
            .Where(a => a.DailyPuzzleId == puzzleId && a.UserOid == oid)
            .ToListAsync());
        return attempt.StartedAtUtc;
    }

    private async Task<DailyPuzzle> SeedPuzzleAsync(DateOnly date)
    {
        DateTimeOffset createdAt = At(date, TimeSpan.Zero);
        var puzzle = new DailyPuzzle
        {
            Id = Guid.CreateVersion7(createdAt),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = ValidClues,
            Solution = ValidSolution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = createdAt.UtcDateTime
        };

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        await db.SaveChangesAsync();
        return puzzle;
    }

    private static DateOnly NextDate() =>
        new DateOnly(2046, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));

    private static DateTimeOffset At(DateOnly date, TimeSpan timeOfDay) =>
        new(date.ToDateTime(TimeOnly.MinValue) + timeOfDay, TimeSpan.Zero);
}
