using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests;

[Collection(LocalDbCollection.Name)]
public sealed class GamesEndpointTests(LocalDbFixture fixture)
{
    private static readonly DateTimeOffset BaseStartUtc =
        new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    private static CreateGameRequest ValidRequest(
        Guid? id = null,
        string difficulty = "Hard",
        string result = GameConstants.ResultWon,
        DateTimeOffset? startedAtUtc = null,
        DateTimeOffset? finishedAtUtc = null,
        int seconds = 412,
        int mistakes = 1,
        int hintsUsed = 0,
        Guid? dailyPuzzleId = null)
    {
        var start = startedAtUtc ?? BaseStartUtc;
        var finish = finishedAtUtc ?? start.AddSeconds(Math.Max(seconds, 1));

        return new CreateGameRequest(
            Id: id ?? Guid.NewGuid(),
            Difficulty: difficulty,
            Result: result,
            StartedAtUtc: start,
            FinishedAtUtc: finish,
            Seconds: seconds,
            Mistakes: mistakes,
            HintsUsed: hintsUsed,
            DailyPuzzleId: dailyPuzzleId);
    }

    [Theory]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Database=LedgerSudokuDev;Trusted_Connection=True;Encrypt=False")]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Database=master;Trusted_Connection=True;Encrypt=False")]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Database=LedgerSudokuTestDb;Trusted_Connection=True;Encrypt=False")]
    [InlineData("Server=(localdb)\\MSSQLLocalDB;Trusted_Connection=True;Encrypt=False")]
    public void LocalDbFixture_RefusesNonTestDatabaseName(string connectionString)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => new LocalDbFixture(connectionString));
        Assert.Contains("Test", ex.Message);
    }

    [Fact]
    public async Task PostGames_WithoutAuth_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.PostAsJsonAsync("/api/games", ValidRequest());

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task GetGames_WithoutAuth_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.GetAsync("/api/games");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task PostGames_NewGame_Returns201AndUpsertsUser()
    {
        var oid = $"user-new-{Guid.NewGuid():N}";
        using var client1 = fixture.CreateAuthenticatedClient(oid, "Alice");
        var req1 = ValidRequest();

        using var resp1 = await client1.PostAsJsonAsync("/api/games", req1);

        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);
        var body1 = await resp1.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(body1);
        Assert.Equal(req1.Id, body1.Id);
        Assert.Equal("created", body1.Status);

        DateTime originalCreatedAt;
        DateTime originalLastSeenAt;
        await using (var db = fixture.CreateDbContext())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal("Alice", user.DisplayName);
            Assert.Equal(DateTimeKind.Utc, user.CreatedAtUtc.Kind);
            originalCreatedAt = user.CreatedAtUtc;
            originalLastSeenAt = user.LastSeenAtUtc;
        }

        // Second write with updated display name updates DisplayName & LastSeenAtUtc, preserving CreatedAtUtc
        using var client2 = fixture.CreateAuthenticatedClient(oid, "Alice Updated");
        var req2 = ValidRequest();
        using var resp2 = await client2.PostAsJsonAsync("/api/games", req2);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);

        await using (var db = fixture.CreateDbContext())
        {
            var user = await db.Users.AsNoTracking().SingleAsync(u => u.Oid == oid);
            Assert.Equal("Alice Updated", user.DisplayName);
            Assert.Equal(originalCreatedAt, user.CreatedAtUtc);
            Assert.True(user.LastSeenAtUtc >= originalLastSeenAt);
        }
    }

    [Fact]
    public async Task PostGames_IdempotentReplayWithUtcAndOffset_Returns200WithoutDuplicate()
    {
        var oid = $"user-idem-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Alice");
        var gameId = Guid.NewGuid();
        var startUtc = new DateTimeOffset(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);
        var finishUtc = new DateTimeOffset(2026, 12, 10, 10, 6, 52, TimeSpan.Zero);

        var first = ValidRequest(id: gameId, startedAtUtc: startUtc, finishedAtUtc: finishUtc, seconds: 412);
        using var resp1 = await client.PostAsJsonAsync("/api/games", first);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        // Exact same instant sent with +02:00 offset
        var plusTwo = TimeSpan.FromHours(2);
        var replay = ValidRequest(
            id: gameId,
            startedAtUtc: startUtc.ToOffset(plusTwo),
            finishedAtUtc: finishUtc.ToOffset(plusTwo),
            seconds: 412);

        using var resp2 = await client.PostAsJsonAsync("/api/games", replay);
        Assert.Equal(HttpStatusCode.OK, resp2.StatusCode);
        var body2 = await resp2.Content.ReadFromJsonAsync<CreateGameResponse>();
        Assert.NotNull(body2);
        Assert.Equal(gameId, body2.Id);
        Assert.Equal("duplicate", body2.Status);

        await using var db = fixture.CreateDbContext();
        Assert.Equal(1, await db.Games.CountAsync(g => g.Id == gameId));
    }

    [Fact]
    public async Task PostGames_SameUserDifferentPayload_Returns409()
    {
        var oid = $"user-diff-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Alice");
        var gameId = Guid.NewGuid();

        var first = ValidRequest(id: gameId, seconds: 300, mistakes: 1);
        using var resp1 = await client.PostAsJsonAsync("/api/games", first);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        var modified = first with { Seconds = 999 };
        using var resp2 = await client.PostAsJsonAsync("/api/games", modified);
        Assert.Equal(HttpStatusCode.Conflict, resp2.StatusCode);

        await using var db = fixture.CreateDbContext();
        var stored = await db.Games.AsNoTracking().SingleAsync(g => g.Id == gameId);
        Assert.Equal(300, stored.Seconds);
    }

    [Fact]
    public async Task PostGames_CrossUserIdCollision_ReturnsIdenticalGeneric409AndLeavesOwnerRowUntouched()
    {
        var oidA = $"user-a-{Guid.NewGuid():N}";
        var oidB = $"user-b-{Guid.NewGuid():N}";
        using var clientA = fixture.CreateAuthenticatedClient(oidA, "Alice");
        using var clientB = fixture.CreateAuthenticatedClient(oidB, "Bob");

        var gameId = Guid.NewGuid();
        var original = ValidRequest(id: gameId, difficulty: "Expert", seconds: 500, mistakes: 2);
        using var createResp = await clientA.PostAsJsonAsync("/api/games", original);
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        // Capture same-user conflict body for comparison
        using var sameUserConflict = await clientA.PostAsJsonAsync("/api/games", original with { Seconds = 501 });
        Assert.Equal(HttpStatusCode.Conflict, sameUserConflict.StatusCode);
        var sameUserBody = await sameUserConflict.Content.ReadAsStringAsync();

        // Cross-user collision with identical payload
        using var crossUserSamePayload = await clientB.PostAsJsonAsync("/api/games", original);
        Assert.Equal(HttpStatusCode.Conflict, crossUserSamePayload.StatusCode);
        var crossUserSameBody = await crossUserSamePayload.Content.ReadAsStringAsync();

        // Cross-user collision with different payload
        using var crossUserDiffPayload = await clientB.PostAsJsonAsync("/api/games", original with { Difficulty = "Easy", Seconds = 10 });
        Assert.Equal(HttpStatusCode.Conflict, crossUserDiffPayload.StatusCode);
        var crossUserDiffBody = await crossUserDiffPayload.Content.ReadAsStringAsync();

        // Bodies must be identical and leak nothing about User A
        Assert.Equal(sameUserBody, crossUserSameBody);
        Assert.Equal(sameUserBody, crossUserDiffBody);
        Assert.DoesNotContain(oidA, crossUserSameBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Alice", crossUserSameBody, StringComparison.OrdinalIgnoreCase);

        // User A's stored row is completely unchanged
        await using var db = fixture.CreateDbContext();
        var stored = await db.Games.AsNoTracking().SingleAsync(g => g.Id == gameId);
        Assert.Equal(oidA, stored.UserOid);
        Assert.Equal("Expert", stored.Difficulty);
        Assert.Equal(500, stored.Seconds);
        Assert.Equal(2, stored.Mistakes);
    }

    [Fact]
    public async Task PostGames_BoundaryValidValues_ZeroAndMaxSeconds_Return201()
    {
        var oid = $"user-bounds-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Bounds");

        var zeroSeconds = ValidRequest(
            startedAtUtc: BaseStartUtc,
            finishedAtUtc: BaseStartUtc,
            seconds: 0,
            mistakes: 0,
            hintsUsed: 0);
        using var resp1 = await client.PostAsJsonAsync("/api/games", zeroSeconds);
        Assert.Equal(HttpStatusCode.Created, resp1.StatusCode);

        var maxSeconds = ValidRequest(
            startedAtUtc: BaseStartUtc.AddDays(-8),
            finishedAtUtc: BaseStartUtc,
            seconds: GameConstants.MaxSeconds,
            mistakes: GameConstants.MaxMistakes,
            hintsUsed: GameConstants.MaxHintsUsed);
        using var resp2 = await client.PostAsJsonAsync("/api/games", maxSeconds);
        Assert.Equal(HttpStatusCode.Created, resp2.StatusCode);
    }

    public static TheoryData<string, CreateGameRequest> InvalidGameRequests()
    {
        var future = DateTimeOffset.UtcNow.AddMinutes(10);
        var tooOld = new DateTimeOffset(2019, 12, 31, 23, 59, 59, TimeSpan.Zero);

        return new TheoryData<string, CreateGameRequest>
        {
            { "empty id", ValidRequest(id: Guid.Empty) },
            { "unknown difficulty", ValidRequest(difficulty: "Extreme") },
            { "wrong-case difficulty", ValidRequest(difficulty: "hard") },
            { "unknown result", ValidRequest(result: "Lost") },
            { "wrong-case result", ValidRequest(result: "won") },
            { "negative seconds", ValidRequest(seconds: -1) },
            { "seconds above 7-day cap", ValidRequest(seconds: GameConstants.MaxSeconds + 1) },
            { "negative mistakes", ValidRequest(mistakes: -1) },
            { "mistakes above cap", ValidRequest(mistakes: GameConstants.MaxMistakes + 1) },
            { "negative hintsUsed", ValidRequest(hintsUsed: -1) },
            { "hintsUsed above 81", ValidRequest(hintsUsed: GameConstants.MaxHintsUsed + 1) },
            { "finishedAt before startedAt", ValidRequest(startedAtUtc: BaseStartUtc, finishedAtUtc: BaseStartUtc.AddSeconds(-1)) },
            { "startedAt too far in future", ValidRequest(startedAtUtc: future, finishedAtUtc: future.AddSeconds(10)) },
            { "finishedAt too far in future", ValidRequest(startedAtUtc: BaseStartUtc, finishedAtUtc: future) },
            { "startedAt before min epoch", ValidRequest(startedAtUtc: tooOld, finishedAtUtc: BaseStartUtc) },
            { "non-null dailyPuzzleId", ValidRequest(dailyPuzzleId: Guid.NewGuid()) }
        };
    }

    [Theory]
    [MemberData(nameof(InvalidGameRequests))]
    public async Task PostGames_InvalidPayload_Returns400(string reason, CreateGameRequest request)
    {
        var oid = $"user-val-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Validator");

        using var response = await client.PostAsJsonAsync("/api/games", request);

        Assert.True(
            response.StatusCode == HttpStatusCode.BadRequest,
            $"Expected 400 BadRequest for '{reason}', got {(int)response.StatusCode} {response.StatusCode}.");
    }

    [Fact]
    public async Task PostGames_ConcurrentDoublePostForBrandNewUser_TwentyIterations_AlwaysOne201AndOne200()
    {
        for (var i = 0; i < 20; i++)
        {
            var oid = $"user-race-{i}-{Guid.NewGuid():N}";
            var gameId = Guid.NewGuid();
            var request = ValidRequest(id: gameId, seconds: 120 + i);

            using var client1 = fixture.CreateAuthenticatedClient(oid, $"Racer{i}");
            using var client2 = fixture.CreateAuthenticatedClient(oid, $"Racer{i}");

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

            async Task<HttpStatusCode> SendAsync(HttpClient c)
            {
                await gate.Task;
                using var resp = await c.PostAsJsonAsync("/api/games", request);
                return resp.StatusCode;
            }

            var t1 = SendAsync(client1);
            var t2 = SendAsync(client2);
            gate.SetResult();

            var codes = await Task.WhenAll(t1, t2);
            Array.Sort(codes);

            Assert.Equal([HttpStatusCode.OK, HttpStatusCode.Created], codes);

            await using var db = fixture.CreateDbContext();
            Assert.Equal(1, await db.Users.CountAsync(u => u.Oid == oid));
            Assert.Equal(1, await db.Games.CountAsync(g => g.Id == gameId));
        }
    }

    [Fact]
    public async Task GetGames_EnforcesOidIsolation_OrdersNewestFirst_AndPagesWithTotal()
    {
        var oidA = $"user-list-a-{Guid.NewGuid():N}";
        var oidB = $"user-list-b-{Guid.NewGuid():N}";
        using var clientA = fixture.CreateAuthenticatedClient(oidA, "Alice");
        using var clientB = fixture.CreateAuthenticatedClient(oidB, "Bob");

        var g1 = ValidRequest(startedAtUtc: BaseStartUtc.AddMinutes(0), finishedAtUtc: BaseStartUtc.AddMinutes(5), seconds: 300);
        var g2 = ValidRequest(startedAtUtc: BaseStartUtc.AddMinutes(10), finishedAtUtc: BaseStartUtc.AddMinutes(15), seconds: 250);
        var g3 = ValidRequest(startedAtUtc: BaseStartUtc.AddMinutes(20), finishedAtUtc: BaseStartUtc.AddMinutes(25), seconds: 200);
        var b1 = ValidRequest(startedAtUtc: BaseStartUtc.AddMinutes(30), finishedAtUtc: BaseStartUtc.AddMinutes(35), seconds: 150);

        // Insert out of chronological order
        Assert.Equal(HttpStatusCode.Created, (await clientA.PostAsJsonAsync("/api/games", g2)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await clientA.PostAsJsonAsync("/api/games", g1)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await clientA.PostAsJsonAsync("/api/games", g3)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await clientB.PostAsJsonAsync("/api/games", b1)).StatusCode);

        // Page 1 (limit=2, offset=0) for User A -> [g3, g2], total=3
        using var page1Resp = await clientA.GetAsync("/api/games?limit=2&offset=0");
        Assert.Equal(HttpStatusCode.OK, page1Resp.StatusCode);
        var page1 = await page1Resp.Content.ReadFromJsonAsync<PagedGamesResponse>();
        Assert.NotNull(page1);
        Assert.Equal(3, page1.Total);
        Assert.Equal(2, page1.Limit);
        Assert.Equal(0, page1.Offset);
        Assert.Equal([g3.Id, g2.Id], page1.Items.Select(x => x.Id).ToArray());

        // Page 2 (limit=2, offset=2) for User A -> [g1], total=3
        using var page2Resp = await clientA.GetAsync("/api/games?limit=2&offset=2");
        Assert.Equal(HttpStatusCode.OK, page2Resp.StatusCode);
        var page2 = await page2Resp.Content.ReadFromJsonAsync<PagedGamesResponse>();
        Assert.NotNull(page2);
        Assert.Equal(3, page2.Total);
        Assert.Equal([g1.Id], page2.Items.Select(x => x.Id).ToArray());

        // User B sees ONLY b1
        using var bResp = await clientB.GetAsync("/api/games");
        Assert.Equal(HttpStatusCode.OK, bResp.StatusCode);
        var bPage = await bResp.Content.ReadFromJsonAsync<PagedGamesResponse>();
        Assert.NotNull(bPage);
        Assert.Equal(1, bPage.Total);
        Assert.Equal([b1.Id], bPage.Items.Select(x => x.Id).ToArray());
    }

    [Theory]
    [InlineData("limit=0")]
    [InlineData("limit=-5")]
    [InlineData("limit=101")]
    [InlineData("offset=-1")]
    public async Task GetGames_InvalidPaging_Returns400(string query)
    {
        var oid = $"user-page-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Pager");

        using var response = await client.GetAsync($"/api/games?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task GetGames_SerializesTimestampsAsUtcEndingWithZ()
    {
        var oid = $"user-utc-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "UtcCheck");

        // Submit using a non-Z offset (+02:00) to also prove conversion to UTC Z on readback
        var plusTwo = TimeSpan.FromHours(2);
        var start = new DateTimeOffset(2026, 12, 10, 12, 0, 0, plusTwo);
        var finish = new DateTimeOffset(2026, 12, 10, 12, 5, 30, plusTwo);
        var req = ValidRequest(startedAtUtc: start, finishedAtUtc: finish, seconds: 330);

        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/api/games", req)).StatusCode);

        using var response = await client.GetAsync("/api/games");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        var rawJson = await response.Content.ReadAsStringAsync();
        using var doc = JsonDocument.Parse(rawJson);
        var item = doc.RootElement.GetProperty("items")[0];

        var startedRaw = item.GetProperty("startedAtUtc").GetString();
        var finishedRaw = item.GetProperty("finishedAtUtc").GetString();
        var receivedRaw = item.GetProperty("receivedAtUtc").GetString();

        Assert.NotNull(startedRaw);
        Assert.NotNull(finishedRaw);
        Assert.NotNull(receivedRaw);
        Assert.EndsWith("Z", startedRaw, StringComparison.Ordinal);
        Assert.EndsWith("Z", finishedRaw, StringComparison.Ordinal);
        Assert.EndsWith("Z", receivedRaw, StringComparison.Ordinal);
        Assert.Equal("2026-12-10T10:00:00Z", startedRaw);
        Assert.Equal("2026-12-10T10:05:30Z", finishedRaw);
    }

    [Fact]
    public async Task GetGameById_OwnGameAndLocationHeader_Returns200()
    {
        var oid = $"user-getbyid-{Guid.NewGuid():N}";
        using var client = fixture.CreateAuthenticatedClient(oid, "Alice");
        var req = ValidRequest(difficulty: "Master", seconds: 777, mistakes: 2, hintsUsed: 1);

        using var postResp = await client.PostAsJsonAsync("/api/games", req);
        Assert.Equal(HttpStatusCode.Created, postResp.StatusCode);
        Assert.NotNull(postResp.Headers.Location);
        Assert.Equal($"/api/games/{req.Id}", postResp.Headers.Location!.OriginalString);

        using var getResp = await client.GetAsync(postResp.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, getResp.StatusCode);

        var game = await getResp.Content.ReadFromJsonAsync<GameDto>();
        Assert.NotNull(game);
        Assert.Equal(req.Id, game.Id);
        Assert.Equal("Master", game.Difficulty);
        Assert.Equal(GameConstants.ResultWon, game.Result);
        Assert.Equal(777, game.Seconds);
        Assert.Equal(2, game.Mistakes);
        Assert.Equal(1, game.HintsUsed);
        Assert.Null(game.DailyPuzzleId);
    }

    [Fact]
    public async Task GetGameById_OtherUsersGameAndUnknownId_ReturnIdentical404()
    {
        var oidA = $"user-get-a-{Guid.NewGuid():N}";
        var oidB = $"user-get-b-{Guid.NewGuid():N}";
        using var clientA = fixture.CreateAuthenticatedClient(oidA, "Alice");
        using var clientB = fixture.CreateAuthenticatedClient(oidB, "Bob");

        var req = ValidRequest();
        using var postResp = await clientA.PostAsJsonAsync("/api/games", req);
        Assert.Equal(HttpStatusCode.Created, postResp.StatusCode);

        using var otherUserResp = await clientB.GetAsync($"/api/games/{req.Id}");
        using var unknownIdResp = await clientB.GetAsync($"/api/games/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.NotFound, otherUserResp.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknownIdResp.StatusCode);

        var otherUserBody = await otherUserResp.Content.ReadAsStringAsync();
        var unknownIdBody = await unknownIdResp.Content.ReadAsStringAsync();
        Assert.Equal(unknownIdBody, otherUserBody);
    }

    [Fact]
    public async Task GetGameById_WithoutAuth_Returns401()
    {
        using var client = fixture.Factory.CreateClient();
        using var response = await client.GetAsync($"/api/games/{Guid.NewGuid()}");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}
