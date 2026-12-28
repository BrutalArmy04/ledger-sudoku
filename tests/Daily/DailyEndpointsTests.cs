using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Api.Daily;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Entities;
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
public sealed class DailyEndpointsTests(LocalDbFixture fixture)
{
    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static int _nextDayOffset;

    [Fact]
    public async Task GetDaily_MissingReturns404AndSeededReturns200WithExactFourPropertiesAndNoStore()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        await using var factory = CreateFactory(clock);
        using var client = factory.CreateClient();

        using var missing = await client.GetAsync("/api/daily");
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        Assert.True(missing.Headers.CacheControl?.NoStore);

        DailyPuzzle seeded = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);
        clock.Advance(DailyReadCache.NotGeneratedYetLifetime);

        using var ok = await client.GetAsync("/api/daily");
        Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        Assert.True(ok.Headers.CacheControl?.NoStore);

        using JsonDocument doc = JsonDocument.Parse(await ok.Content.ReadAsStringAsync());
        JsonElement root = doc.RootElement;
        string[] props = root.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();
        Assert.Equal(["clueCount", "dailyPuzzleId", "date", "difficulty"], props);
        Assert.Equal(seeded.Id, root.GetProperty("dailyPuzzleId").GetGuid());
        Assert.Equal(date.ToString("yyyy-MM-dd"), root.GetProperty("date").GetString());
        Assert.Equal("Hard", root.GetProperty("difficulty").GetString());
        Assert.Equal(28, root.GetProperty("clueCount").GetInt32());
    }

    [Fact]
    public async Task StartDaily_RequiresAuthAndReturns404WithoutPuzzle()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        await using var factory = CreateFactory(clock);

        using var anonClient = factory.CreateClient();
        using var unauth = await anonClient.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.Unauthorized, unauth.StatusCode);

        using var authedClient = CreateAuthedClient(factory, $"start-404-{Guid.NewGuid():N}", "Player");
        using var notFound = await authedClient.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.NotFound, notFound.StatusCode);
        Assert.True(notFound.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task StartDaily_Idempotent_ReturnsSameStartedAtAndIdenticalToken_NoSolution_TracksCompleted()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 5, 789)); // sub-second to verify truncation
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);

        await using var factory = CreateFactory(clock);
        using var client = CreateAuthedClient(factory, $"start-idem-{Guid.NewGuid():N}", "Alice");

        using var resp1 = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, resp1.StatusCode);
        Assert.True(resp1.Headers.CacheControl?.NoStore);
        string json1 = await resp1.Content.ReadAsStringAsync();

        clock.Advance(TimeSpan.FromMinutes(3));

        using var resp2 = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        Assert.True(resp2.Headers.CacheControl?.NoStore);
        string json2 = await resp2.Content.ReadAsStringAsync();

        using JsonDocument doc1 = JsonDocument.Parse(json1);
        using JsonDocument doc2 = JsonDocument.Parse(json2);

        Assert.False(doc1.RootElement.TryGetProperty("solution", out _));
        Assert.Equal(ValidClues, doc1.RootElement.GetProperty("clues").GetString());
        Assert.False(doc1.RootElement.GetProperty("completed").GetBoolean());

        string started1 = doc1.RootElement.GetProperty("startedAtUtc").GetString()!;
        string started2 = doc2.RootElement.GetProperty("startedAtUtc").GetString()!;
        string token1 = doc1.RootElement.GetProperty("token").GetString()!;
        string token2 = doc2.RootElement.GetProperty("token").GetString()!;

        Assert.Equal(started1, started2);
        Assert.Equal(token1, token2);
        Assert.EndsWith("Z", started1, StringComparison.Ordinal);

        // Submit valid solution -> start again now reports completed = true
        using var submitResp = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token = token1,
            submittedGrid = ValidSolution,
            clientSeconds = 178
        });
        Assert.Equal(HttpStatusCode.Accepted, submitResp.StatusCode);

        using var resp3 = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, resp3.StatusCode);
        using JsonDocument doc3 = JsonDocument.Parse(await resp3.Content.ReadAsStringAsync());
        Assert.True(doc3.RootElement.GetProperty("completed").GetBoolean());
    }

    [Fact]
    public async Task SubmitDaily_InvalidStates_Return400WithNoStore()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);

        await using var factory = CreateFactory(clock);
        string aliceOid = $"submit-alice-{Guid.NewGuid():N}";
        string bobOid = $"submit-bob-{Guid.NewGuid():N}";
        using var alice = CreateAuthedClient(factory, aliceOid, "Alice");
        using var bob = CreateAuthedClient(factory, bobOid, "Bob");

        // 1) Submit without prior /start -> 400 (using a bogus token)
        using var noStart = await alice.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token = "invalid.token",
            submittedGrid = ValidSolution,
            clientSeconds = 10
        });
        Assert.Equal(HttpStatusCode.BadRequest, noStart.StatusCode);
        Assert.True(noStart.Headers.CacheControl?.NoStore);

        // Alice starts
        string aliceToken = await StartAndGetTokenAsync(alice);

        // 2) Tampered token -> 400
        string[] parts = aliceToken.Split('.');
        string tampered = parts[0] + "." + new string(parts[1].Reverse().ToArray());
        using var badSig = await alice.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token = tampered,
            submittedGrid = ValidSolution,
            clientSeconds = 15
        });
        Assert.Equal(HttpStatusCode.BadRequest, badSig.StatusCode);
        Assert.True(badSig.Headers.CacheControl?.NoStore);

        // 3) Another user's token (Bob submits Alice's token) -> 400
        using var foreign = await bob.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token = aliceToken,
            submittedGrid = ValidSolution,
            clientSeconds = 15
        });
        Assert.Equal(HttpStatusCode.BadRequest, foreign.StatusCode);
        Assert.True(foreign.Headers.CacheControl?.NoStore);

        // 4) Expired token (24h + 1s later) -> 400
        clock.Advance(TimeSpan.FromHours(24).Add(TimeSpan.FromSeconds(1)));
        using var expired = await alice.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token = aliceToken,
            submittedGrid = ValidSolution,
            clientSeconds = 15
        });
        Assert.Equal(HttpStatusCode.BadRequest, expired.StatusCode);
        Assert.True(expired.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task SubmitDaily_ValidThenStatusVerifiedThenRepeat409_AndStatusIsolation()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);

        await using var factory = CreateFactory(clock);
        using var alice = CreateAuthedClient(factory, $"valid-alice-{Guid.NewGuid():N}", "Alice");
        using var bob = CreateAuthedClient(factory, $"valid-bob-{Guid.NewGuid():N}", "Bob");

        string token = await StartAndGetTokenAsync(alice);
        clock.Advance(TimeSpan.FromSeconds(145));

        Guid gameId = Guid.NewGuid();
        using var submitResp = await alice.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId,
            dailyPuzzleId = puzzle.Id,
            token,
            submittedGrid = ValidSolution,
            clientSeconds = 140
        });

        Assert.Equal(HttpStatusCode.Accepted, submitResp.StatusCode);
        Assert.True(submitResp.Headers.CacheControl?.NoStore);
        using (JsonDocument submitDoc = JsonDocument.Parse(await submitResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(gameId, submitDoc.RootElement.GetProperty("gameId").GetGuid());
            Assert.Equal(puzzle.Id, submitDoc.RootElement.GetProperty("dailyPuzzleId").GetGuid());
            Assert.Equal("queued", submitDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(145, submitDoc.RootElement.GetProperty("serverElapsedSeconds").GetInt32());
        }

        // Status -> verified (DevFake processes in-process)
        using var statusResp = await alice.GetAsync($"/api/daily/status/{gameId}");
        Assert.Equal(HttpStatusCode.OK, statusResp.StatusCode);
        Assert.True(statusResp.Headers.CacheControl?.NoStore);
        using (JsonDocument statusDoc = JsonDocument.Parse(await statusResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal(gameId, statusDoc.RootElement.GetProperty("gameId").GetGuid());
            Assert.Equal(puzzle.Id, statusDoc.RootElement.GetProperty("dailyPuzzleId").GetGuid());
            Assert.Equal("verified", statusDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(145, statusDoc.RootElement.GetProperty("serverElapsedSeconds").GetInt32());
            Assert.EndsWith("Z", statusDoc.RootElement.GetProperty("verifiedAtUtc").GetString(), StringComparison.Ordinal);
        }

        // Submit again after verified -> 409 Conflict
        using var duplicateResp = await alice.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = Guid.NewGuid(),
            dailyPuzzleId = puzzle.Id,
            token,
            submittedGrid = ValidSolution,
            clientSeconds = 150
        });
        Assert.Equal(HttpStatusCode.Conflict, duplicateResp.StatusCode);
        Assert.True(duplicateResp.Headers.CacheControl?.NoStore);

        // Status for unknown gameId -> 404 with no-store
        using var unknownStatus = await alice.GetAsync($"/api/daily/status/{Guid.NewGuid()}");
        Assert.Equal(HttpStatusCode.NotFound, unknownStatus.StatusCode);
        Assert.True(unknownStatus.Headers.CacheControl?.NoStore);

        // Status for Alice's gameId requested by Bob -> 404 with no-store
        using var otherUserStatus = await bob.GetAsync($"/api/daily/status/{gameId}");
        Assert.Equal(HttpStatusCode.NotFound, otherUserStatus.StatusCode);
        Assert.True(otherUserStatus.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task SubmitDaily_WrongGridRejectedThenResubmitWithNewGameIdVerified()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);

        await using var factory = CreateFactory(clock);
        using var client = CreateAuthedClient(factory, $"resubmit-{Guid.NewGuid():N}", "Charlie");

        string token = await StartAndGetTokenAsync(client);
        clock.Advance(TimeSpan.FromSeconds(50));

        // Wrong solution (index 0 is non-given '9', replace with '1')
        char[] wrong = ValidSolution.ToCharArray();
        wrong[0] = '1';
        Guid badGameId = Guid.NewGuid();

        using var badSubmit = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = badGameId,
            dailyPuzzleId = puzzle.Id,
            token,
            submittedGrid = new string(wrong),
            clientSeconds = 48
        });
        Assert.Equal(HttpStatusCode.Accepted, badSubmit.StatusCode);
        Assert.True(badSubmit.Headers.CacheControl?.NoStore);

        // Status for badGameId -> rejected (with NO serverElapsedSeconds or verifiedAtUtc)
        using var rejectedResp = await client.GetAsync($"/api/daily/status/{badGameId}");
        Assert.Equal(HttpStatusCode.OK, rejectedResp.StatusCode);
        Assert.True(rejectedResp.Headers.CacheControl?.NoStore);
        using (JsonDocument rejectedDoc = JsonDocument.Parse(await rejectedResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("rejected", rejectedDoc.RootElement.GetProperty("status").GetString());
            Assert.False(rejectedDoc.RootElement.TryGetProperty("serverElapsedSeconds", out _));
            Assert.False(rejectedDoc.RootElement.TryGetProperty("verifiedAtUtc", out _));
        }

        // Resubmit with a NEW gameId and the correct grid -> verified (proves RejectedAtUtc reset)
        clock.Advance(TimeSpan.FromSeconds(30));
        Guid goodGameId = Guid.NewGuid();

        using var goodSubmit = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = goodGameId,
            dailyPuzzleId = puzzle.Id,
            token,
            submittedGrid = ValidSolution,
            clientSeconds = 78
        });
        Assert.Equal(HttpStatusCode.Accepted, goodSubmit.StatusCode);

        using var verifiedResp = await client.GetAsync($"/api/daily/status/{goodGameId}");
        Assert.Equal(HttpStatusCode.OK, verifiedResp.StatusCode);
        Assert.True(verifiedResp.Headers.CacheControl?.NoStore);
        using (JsonDocument verifiedDoc = JsonDocument.Parse(await verifiedResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("verified", verifiedDoc.RootElement.GetProperty("status").GetString());
            Assert.Equal(80, verifiedDoc.RootElement.GetProperty("serverElapsedSeconds").GetInt32());
        }
    }

    [Fact]
    public async Task SubmitDaily_AfterRejection_NewSubmissionIsPendingAndMessageIsWellFormed()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);
        var capturingPublisher = new CapturingResultPublisher();

        await using var factory = fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<TimeProvider>();
                services.AddSingleton<TimeProvider>(clock);
                services.RemoveAll<IResultPublisher>();
                services.AddSingleton<IResultPublisher>(capturingPublisher);
            });
        });

        string oid = $"pending-capture-{Guid.NewGuid():N}";
        const string displayName = "Dana";
        using var client = CreateAuthedClient(factory, oid, displayName);

        using var startResp = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, startResp.StatusCode);
        using JsonDocument startDoc = JsonDocument.Parse(await startResp.Content.ReadAsStringAsync());
        string token = startDoc.RootElement.GetProperty("token").GetString()!;
        DateTime startedAtUtc = startDoc.RootElement.GetProperty("startedAtUtc").GetDateTime().ToUniversalTime();

        // Simulate an earlier rejected submission directly in SQL
        Guid oldGameId = Guid.NewGuid();
        DateTime rejectedAtUtc = clock.GetUtcNow().UtcDateTime;
        await using (var db = fixture.CreateDbContext())
        {
            await db.DailyAttempts
                .Where(a => a.DailyPuzzleId == puzzle.Id && a.UserOid == oid)
                .ExecuteUpdateAsync(setters => setters
                    .SetProperty(a => a.SubmittedGameId, oldGameId)
                    .SetProperty(a => a.RejectedAtUtc, rejectedAtUtc));
        }

        // Advance clock 42 s and submit a NEW gameId
        clock.Advance(TimeSpan.FromSeconds(42));
        DateTime submitNowUtc = clock.GetUtcNow().UtcDateTime;
        Guid newGameId = Guid.NewGuid();
        const int clientSeconds = 40;

        using var submitResp = await client.PostAsJsonAsync("/api/daily/submit", new
        {
            gameId = newGameId,
            dailyPuzzleId = puzzle.Id,
            token,
            submittedGrid = ValidSolution,
            clientSeconds
        });
        Assert.Equal(HttpStatusCode.Accepted, submitResp.StatusCode);

        // Status for newGameId must be "pending" (fails if RejectedAtUtc was not reset to null)
        using var newStatusResp = await client.GetAsync($"/api/daily/status/{newGameId}");
        Assert.Equal(HttpStatusCode.OK, newStatusResp.StatusCode);
        Assert.True(newStatusResp.Headers.CacheControl?.NoStore);
        using (JsonDocument statusDoc = JsonDocument.Parse(await newStatusResp.Content.ReadAsStringAsync()))
        {
            Assert.Equal("pending", statusDoc.RootElement.GetProperty("status").GetString());
            Assert.False(statusDoc.RootElement.TryGetProperty("serverElapsedSeconds", out _));
            Assert.False(statusDoc.RootElement.TryGetProperty("verifiedAtUtc", out _));
        }

        // Status for oldGameId is now 404 (attempt points to newGameId)
        using var oldStatusResp = await client.GetAsync($"/api/daily/status/{oldGameId}");
        Assert.Equal(HttpStatusCode.NotFound, oldStatusResp.StatusCode);

        // Verify the single captured GameResultMessage
        GameResultMessage captured = Assert.Single(capturingPublisher.Messages);
        Assert.Equal(GameResultMessage.CurrentSchemaVersion, captured.SchemaVersion);
        Assert.Equal(newGameId, captured.GameId);
        Assert.Equal(oid, captured.UserOid);
        Assert.Equal(displayName, captured.DisplayName);
        Assert.Equal(puzzle.Id, captured.DailyPuzzleId);
        Assert.Equal(date.ToString("yyyy-MM-dd"), captured.PuzzleDate);
        Assert.Equal(ValidSolution, captured.SubmittedGrid);
        Assert.Equal(startedAtUtc, captured.StartedAtUtc);
        Assert.Equal(submitNowUtc, captured.SubmittedAtUtc);
        Assert.Equal(42, captured.ServerElapsedSeconds);
        Assert.Equal(clientSeconds, captured.ClientSeconds);
    }

    [Fact]
    public async Task DailyStatus_SecondGameIdAfterFirstWasScored_ReturnsVerifiedWithTheExistingScore()
    {
        DateOnly date = NextDate();
        var clock = new TestTimeProvider(ToUtc(date, 10, 0, 0));
        DailyPuzzle puzzle = await SeedPuzzleAsync(date, clock.GetUtcNow().UtcDateTime);
        var publisher = new CapturingResultPublisher();
        await using var factory = CreateFactory(clock).WithWebHostBuilder(builder =>
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IResultPublisher>();
                services.AddSingleton<IResultPublisher>(publisher);
            }));
        using var client = CreateAuthedClient(factory, $"second-id-{Guid.NewGuid():N}", "Erin");
        string token = await StartAndGetTokenAsync(client);

        // Both results are queued before either is processed, so the attempt points to the second game.
        Guid firstGameId = Guid.NewGuid();
        Guid secondGameId = Guid.NewGuid();
        foreach (Guid gameId in new[] { firstGameId, secondGameId })
        {
            clock.Advance(TimeSpan.FromSeconds(30));
            using var submitted = await client.PostAsJsonAsync("/api/daily/submit", new
            {
                gameId,
                dailyPuzzleId = puzzle.Id,
                token,
                submittedGrid = ValidSolution,
                clientSeconds = 30
            });
            Assert.Equal(HttpStatusCode.Accepted, submitted.StatusCode);
        }

        Assert.Equal(0, await GetTotalEntriesAsync(client));
        var outcomes = new List<ProcessOutcome>();
        foreach (GameResultMessage message in publisher.Messages)
        {
            await using var db = fixture.CreateDbContext();
            string body = JsonSerializer.Serialize(message, GameResultMessage.JsonOptions);
            outcomes.Add((await new GameResultProcessor(db, clock).ProcessAsync(body)).Outcome);
        }

        Assert.Equal([ProcessOutcome.Accepted, ProcessOutcome.Duplicate], outcomes);

        using var response = await client.GetAsync($"/api/daily/status/{secondGameId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument status = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("verified", status.RootElement.GetProperty("status").GetString());
        Assert.Equal(secondGameId, status.RootElement.GetProperty("gameId").GetGuid());
        Assert.Equal(puzzle.Id, status.RootElement.GetProperty("dailyPuzzleId").GetGuid());
        Assert.Equal(30, status.RootElement.GetProperty("serverElapsedSeconds").GetInt32());
        Assert.Equal(clock.GetUtcNow().UtcDateTime, status.RootElement.GetProperty("verifiedAtUtc").GetDateTime());
        Assert.Equal(1, await GetTotalEntriesAsync(client));
    }

    private static async Task<int> GetTotalEntriesAsync(HttpClient client)
    {
        using JsonDocument leaderboard = JsonDocument.Parse(await client.GetStringAsync("/api/leaderboard"));
        return leaderboard.RootElement.GetProperty("totalEntries").GetInt32();
    }

    private sealed class CapturingResultPublisher : IResultPublisher
    {
        public ConcurrentQueue<GameResultMessage> Messages { get; } = new();

        public Task PublishAsync(GameResultMessage message, CancellationToken ct = default)
        {
            Messages.Enqueue(message);
            return Task.CompletedTask;
        }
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

    private static HttpClient CreateAuthedClient(WebApplicationFactory<Program> factory, string oid, string displayName)
    {
        HttpClient client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", $"dev:{oid}:{displayName}");
        return client;
    }

    private static async Task<string> StartAndGetTokenAsync(HttpClient client)
    {
        using var resp = await client.PostAsync("/api/daily/start", content: null);
        Assert.Equal(HttpStatusCode.OK, resp.StatusCode);
        using JsonDocument doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
        return doc.RootElement.GetProperty("token").GetString()!;
    }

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

    private static DateOnly NextDate() =>
        new DateOnly(2033, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));

    private static DateTimeOffset ToUtc(DateOnly date, int hour, int minute, int second, int ms = 0) =>
        new(date.Year, date.Month, date.Day, hour, minute, second, ms, TimeSpan.Zero);
}
