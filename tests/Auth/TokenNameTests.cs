using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Xunit;

namespace LedgerSudoku.Tests.Auth;

// Follows one name from the token through a whole Daily: start, submit, queue, SQL, leaderboard and logs.
[Collection(LocalDbCollection.Name)]
public sealed class TokenNameTests(LocalDbFixture fixture)
{
    private const string TokenName = "Zebediah Quux";
    private const string Email = "zebediah.quux@example.com";

    private const string Clues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string Solution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static int _nextDayOffset;

    [Theory]
    [InlineData("true")]
    [InlineData("false")]
    [InlineData(null)]
    public async Task TokenName_IsPublishedOnlyWhenTurnedOn(string? useTokenName)
    {
        string oid = Guid.NewGuid().ToString("D");
        bool isPublished = useTokenName == "true";
        string expected = isPublished ? TokenName : PublicDisplayName.From(null, oid);
        DateOnly date = await SeedDailyAsync();
        var publisher = new RecordingPublisher();
        var logs = new RecordingLogs();
        using var tenant = new FakeEntraTenant();
        await using var api = CreateApi(tenant, useTokenName, date, publisher, logs);
        using HttpClient client = SignIn(api, tenant, oid);

        using JsonDocument me = await ReadAsync(await client.GetAsync("/api/me"));
        using JsonDocument started = await ReadAsync(await client.PostAsync("/api/daily/start", null));
        using HttpResponseMessage submitted = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = started.RootElement.GetProperty("dailyPuzzleId").GetGuid(),
            token = started.RootElement.GetProperty("token").GetString(),
            submittedGrid = Solution,
            clientSeconds = 60
        });
        Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);

        GameResultMessage message = Assert.Single(publisher.Messages);
        string queued = JsonSerializer.Serialize(message, GameResultMessage.JsonOptions);
        await using var db = fixture.CreateDbContext();
        ProcessResult processed = await new GameResultProcessor(db, Clock(date))
            .ProcessAsync(queued, CancellationToken.None);
        User user = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
        string leaderboard = await client.GetStringAsync($"/api/leaderboard?date={date:yyyy-MM-dd}");

        Assert.Equal(expected, me.RootElement.GetProperty("displayName").GetString());
        Assert.DoesNotContain("displayName", queued, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(expected, queued);
        Assert.Equal(expected, user.DisplayName);
        Assert.True(leaderboard.Contains(expected), $"{processed.Outcome} {processed.Reason}: {leaderboard}");
        Assert.NotEmpty(logs.Lines);
        Assert.DoesNotContain(logs.Lines, line => line.Contains(Email) || line.Contains("Zebediah") || line.Contains("Quux"));
    }

    [Fact]
    public async Task NameStoredEarlier_IsHiddenOnceTokenNamesAreOff()
    {
        string oid = Guid.NewGuid().ToString("D");
        DateOnly date = await SeedDailyAsync(oid);
        using var tenant = new FakeEntraTenant();

        foreach ((string? setting, bool isShown) in new[] { ("true", true), ("false", false) })
        {
            await using var api = CreateApi(tenant, setting, date, new RecordingPublisher(), new RecordingLogs());
            using HttpClient client = api.CreateClient();
            string leaderboard = await client.GetStringAsync($"/api/leaderboard?date={date:yyyy-MM-dd}");

            Assert.Equal(isShown, leaderboard.Contains(TokenName));
            Assert.Equal(!isShown, leaderboard.Contains(PublicDisplayName.From(null, oid)));
        }
    }

    private WebApplicationFactory<Program> CreateApi(
        FakeEntraTenant tenant, string? useTokenName, DateOnly date, RecordingPublisher publisher, RecordingLogs logs) =>
        tenant.CreateApi(fixture.ConnectionString, useTokenName).WithWebHostBuilder(builder =>
        {
            builder.ConfigureLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddFilter(_ => true).AddProvider(logs));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(Clock(date));
                services.RemoveAll<IResultPublisher>();
                services.AddSingleton<IResultPublisher>(publisher);
            });
        });

    private static HttpClient SignIn(WebApplicationFactory<Program> api, FakeEntraTenant tenant, string oid)
    {
        HttpClient client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", tenant.Token(
            ("oid", oid),
            ("name", TokenName),
            ("given_name", "Zebediah"),
            ("family_name", "Quux"),
            ("email", Email),
            ("preferred_username", Email)));
        return client;
    }

    private static async Task<JsonDocument> ReadAsync(HttpResponseMessage response)
    {
        using (response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        }
    }

    // Creates a Daily on a date of its own. With an oid, that player already has a score and a stored name.
    private async Task<DateOnly> SeedDailyAsync(string? scoredOid = null)
    {
        DateOnly date = new DateOnly(2048, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));
        DateTime nowUtc = Clock(date).GetUtcNow().UtcDateTime;
        var puzzle = new DailyPuzzle
        {
            Id = Guid.NewGuid(),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = Clues,
            Solution = Solution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = nowUtc
        };

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        if (scoredOid is not null)
        {
            await UserUpserter.UpsertAsync(db, scoredOid, TokenName, nowUtc);
            db.DailyScores.Add(new DailyScore
            {
                Id = Guid.NewGuid(),
                GameId = Guid.NewGuid(),
                DailyPuzzleId = puzzle.Id,
                UserOid = scoredOid,
                ServerElapsedSeconds = 60,
                ClientSeconds = 60,
                SubmittedAtUtc = nowUtc,
                VerifiedAtUtc = nowUtc
            });
        }

        await db.SaveChangesAsync();
        return date;
    }

    private static TestTimeProvider Clock(DateOnly date) => new(new DateTimeOffset(date, new TimeOnly(12, 0), TimeSpan.Zero));

    private sealed class RecordingPublisher : IResultPublisher
    {
        public ConcurrentQueue<GameResultMessage> Messages { get; } = new();

        public Task PublishAsync(GameResultMessage message, CancellationToken ct = default)
        {
            Messages.Enqueue(message);
            return Task.CompletedTask;
        }
    }

    private sealed class RecordingLogs : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
            Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
