using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class GameResultProcessorTests(LocalDbFixture fixture)
{
    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static readonly DateTimeOffset BaseTime = new(2032, 1, 1, 12, 0, 0, TimeSpan.Zero);
    private static int _nextDayOffset;

    [Fact]
    public async Task ProcessAsync_ValidMessage_ReturnsAcceptedAndWritesDailyScoreAndGame()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        DateTime submittedUtc = attemptStart.AddSeconds(372);
        DateTime verifiedUtc = attemptStart.AddSeconds(375);
        var clock = new TestTimeProvider(new DateTimeOffset(verifiedUtc));

        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, submittedUtc, 372, 365));

        ProcessResult result;
        await using (var db = fixture.CreateDbContext())
        {
            var processor = new GameResultProcessor(db, clock);
            result = await processor.ProcessAsync(body);
        }

        Assert.Equal(ProcessOutcome.Accepted, result.Outcome);
        Assert.Null(result.Reason);

        await using (var db = fixture.CreateDbContext())
        {
            DailyScore score = await db.DailyScores.AsNoTracking().SingleAsync(s => s.GameId == gameId);
            Assert.Equal(7, score.Id.Version);
            Assert.Equal(puzzle.Id, score.DailyPuzzleId);
            Assert.Equal(oid, score.UserOid);
            Assert.Equal(372, score.ServerElapsedSeconds);
            Assert.Equal(365, score.ClientSeconds);
            Assert.Equal(submittedUtc, score.SubmittedAtUtc);
            Assert.Equal(verifiedUtc, score.VerifiedAtUtc);

            Game game = await db.Games.AsNoTracking().SingleAsync(g => g.Id == gameId);
            Assert.Equal(oid, game.UserOid);
            Assert.Equal(puzzle.Difficulty, game.Difficulty);
            Assert.Equal(GameConstants.ResultWon, game.Result);
            Assert.Equal(attemptStart, game.StartedAtUtc);
            Assert.Equal(submittedUtc, game.FinishedAtUtc);
            Assert.Equal(372, game.Seconds);
            Assert.Equal(0, game.Mistakes);
            Assert.Equal(0, game.HintsUsed);
            Assert.Equal(puzzle.Id, game.DailyPuzzleId);
            Assert.Equal(verifiedUtc, game.ReceivedAtUtc);
        }
    }

    [Fact]
    public async Task ProcessAsync_DuplicateSameGameId_ReturnsDuplicateWithoutNewRows()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddSeconds(200)));
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, attemptStart.AddSeconds(199), 199, 195));

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(ProcessOutcome.Accepted, (await new GameResultProcessor(db, clock).ProcessAsync(body)).Outcome);
        }

        await using (var db = fixture.CreateDbContext())
        {
            ProcessResult replay = await new GameResultProcessor(db, clock).ProcessAsync(body);
            Assert.Equal(ProcessOutcome.Duplicate, replay.Outcome);
            Assert.Null(replay.Reason);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(1, await db.DailyScores.CountAsync(s => s.DailyPuzzleId == puzzle.Id && s.UserOid == oid));
            Assert.Equal(1, await db.Games.CountAsync(g => g.DailyPuzzleId == puzzle.Id && g.UserOid == oid));
        }
    }

    [Fact]
    public async Task ProcessAsync_SecondGameIdSameUserAndDay_ReturnsDuplicateWithoutNewRows()
    {
        var (puzzle, oid, attemptStart, firstGameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddSeconds(200)));
        string firstBody = Serialize(MakeMessage(puzzle, oid, firstGameId, attemptStart, attemptStart.AddSeconds(190), 190, 185));

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(ProcessOutcome.Accepted, (await new GameResultProcessor(db, clock).ProcessAsync(firstBody)).Outcome);
        }

        Guid secondGameId = Guid.NewGuid();
        string secondBody = Serialize(MakeMessage(puzzle, oid, secondGameId, attemptStart, attemptStart.AddSeconds(195), 195, 190));

        await using (var db = fixture.CreateDbContext())
        {
            ProcessResult second = await new GameResultProcessor(db, clock).ProcessAsync(secondBody);
            Assert.Equal(ProcessOutcome.Duplicate, second.Outcome);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.Equal(1, await db.DailyScores.CountAsync(s => s.DailyPuzzleId == puzzle.Id && s.UserOid == oid));
            Assert.False(await db.Games.AnyAsync(g => g.Id == secondGameId));
        }
    }

    [Fact]
    public async Task ProcessAsync_InvalidJsonSchemaOrEmptyIds_ReturnsDeadLetter()
    {
        var clock = new TestTimeProvider(BaseTime);
        await using var db = fixture.CreateDbContext();
        var processor = new GameResultProcessor(db, clock);

        Assert.Equal(ProcessOutcome.DeadLetter, (await processor.ProcessAsync("{bad json")).Outcome);
        Assert.Equal(ProcessOutcome.DeadLetter, (await processor.ProcessAsync("")).Outcome);

        var badVersion = new GameResultMessage
        {
            SchemaVersion = 2,
            GameId = Guid.NewGuid(),
            UserOid = "user-v2",
            DailyPuzzleId = Guid.NewGuid(),
            SubmittedGrid = ValidSolution,
            StartedAtUtc = BaseTime.UtcDateTime,
            SubmittedAtUtc = BaseTime.UtcDateTime.AddSeconds(10)
        };
        Assert.Equal(ProcessOutcome.DeadLetter, (await processor.ProcessAsync(Serialize(badVersion))).Outcome);

        var emptyIds = new GameResultMessage
        {
            SchemaVersion = 1,
            GameId = Guid.Empty,
            UserOid = "user-empty",
            DailyPuzzleId = Guid.NewGuid(),
            SubmittedGrid = ValidSolution
        };
        Assert.Equal(ProcessOutcome.DeadLetter, (await processor.ProcessAsync(Serialize(emptyIds))).Outcome);
    }

    [Fact]
    public async Task ProcessAsync_UnknownPuzzle_ReturnsDeadLetter()
    {
        var clock = new TestTimeProvider(BaseTime);
        var msg = new GameResultMessage
        {
            SchemaVersion = 1,
            GameId = Guid.NewGuid(),
            UserOid = "user-unknown-puzzle",
            DisplayName = "Unknown",
            DailyPuzzleId = Guid.NewGuid(),
            PuzzleDate = "2032-01-01",
            SubmittedGrid = ValidSolution,
            StartedAtUtc = BaseTime.UtcDateTime,
            SubmittedAtUtc = BaseTime.UtcDateTime.AddSeconds(60),
            ServerElapsedSeconds = 60,
            ClientSeconds = 60
        };

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(Serialize(msg));
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("unknown-puzzle", result.Reason);
    }

    [Theory]
    [InlineData("123")]
    [InlineData("072815634836479512154362987369584271781623459245791368497136825513248796628957143")]
    [InlineData("x72815634836479512154362987369584271781623459245791368497136825513248796628957143")]
    public async Task ProcessAsync_BadGrid_ReturnsDeadLetter(string badGrid)
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddSeconds(60)));
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, attemptStart.AddSeconds(50), 50, 50, grid: badGrid));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("bad-grid", result.Reason);
    }

    [Fact]
    public async Task ProcessAsync_NoAttempt_ReturnsDeadLetter()
    {
        DailyPuzzle puzzle = await SeedPuzzleOnlyAsync();
        string oid = $"no-attempt-{Guid.NewGuid():N}";
        var clock = new TestTimeProvider(BaseTime.AddMinutes(5));
        string body = Serialize(MakeMessage(puzzle, oid, Guid.NewGuid(), BaseTime.UtcDateTime, BaseTime.UtcDateTime.AddSeconds(60), 60, 60));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("no-attempt", result.Reason);
    }

    [Fact]
    public async Task ProcessAsync_StartMismatch_ReturnsDeadLetter()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddMinutes(5)));
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart.AddSeconds(5), attemptStart.AddSeconds(60), 55, 55));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("start-mismatch", result.Reason);
    }

    [Fact]
    public async Task ProcessAsync_TamperedGivens_ReturnsDeadLetter()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddMinutes(5)));
        // Index 1 is given '7' in ValidClues -> alter it to '8'
        char[] tampered = ValidSolution.ToCharArray();
        tampered[1] = '8';
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, attemptStart.AddSeconds(60), 60, 60, grid: new string(tampered)));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("givens-tampered", result.Reason);
    }

    [Fact]
    public async Task ProcessAsync_WrongSolutionWithGivensIntact_ReturnsDeadLetter()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddMinutes(5)));
        // Index 0 is empty ('0') in ValidClues, solution is '9' -> alter it to '1'
        char[] wrong = ValidSolution.ToCharArray();
        wrong[0] = '1';
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, attemptStart.AddSeconds(60), 60, 60, grid: new string(wrong)));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("wrong-solution", result.Reason);
    }

    [Theory]
    [InlineData(-1, 60, 60)]
    [InlineData(86401, 60, 60)]
    [InlineData(60, -1, 60)]
    [InlineData(60, 604801, 60)]
    [InlineData(60, 60, -5)] // submittedAtUtc < startedAtUtc
    public async Task ProcessAsync_BadTiming_ReturnsDeadLetter(
        int serverElapsed,
        int clientSeconds,
        int submittedOffsetSeconds)
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddMinutes(5)));
        DateTime submittedUtc = attemptStart.AddSeconds(submittedOffsetSeconds);
        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, submittedUtc, serverElapsed, clientSeconds));

        await using var db = fixture.CreateDbContext();
        ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
        Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
        Assert.Equal("bad-timing", result.Reason);
    }

    [Fact]
    public async Task ProcessAsync_GameIdCollisionWithClassicGame_ReturnsDeadLetter()
    {
        var (puzzle, oid, attemptStart, gameId) = await SeedPuzzleAndAttemptAsync();
        var clock = new TestTimeProvider(new DateTimeOffset(attemptStart.AddMinutes(5)));

        // Pre-seed a classic game using the same gameId
        await using (var db = fixture.CreateDbContext())
        {
            db.Games.Add(new Game
            {
                Id = gameId,
                UserOid = oid,
                Difficulty = "Easy",
                Result = GameConstants.ResultWon,
                StartedAtUtc = attemptStart.AddHours(-1),
                FinishedAtUtc = attemptStart.AddHours(-1).AddSeconds(90),
                Seconds = 90,
                Mistakes = 0,
                HintsUsed = 0,
                DailyPuzzleId = null,
                ReceivedAtUtc = attemptStart.AddHours(-1).AddSeconds(91)
            });
            await db.SaveChangesAsync();
        }

        string body = Serialize(MakeMessage(puzzle, oid, gameId, attemptStart, attemptStart.AddSeconds(60), 60, 60));

        await using (var db = fixture.CreateDbContext())
        {
            ProcessResult result = await new GameResultProcessor(db, clock).ProcessAsync(body);
            Assert.Equal(ProcessOutcome.DeadLetter, result.Outcome);
            Assert.Equal("game-id-collision", result.Reason);
        }

        await using (var db = fixture.CreateDbContext())
        {
            Assert.False(await db.DailyScores.AnyAsync(s => s.GameId == gameId));
        }
    }

    [Fact]
    public async Task ProcessAsync_DeadLetter_SetsRejectedAtUtcOnlyWhenSubmittedGameIdMatches()
    {
        Guid matchingGameId = Guid.NewGuid();
        Guid otherGameId = Guid.NewGuid();

        var (puzzle1, oid1, start1, _) = await SeedPuzzleAndAttemptAsync(submittedGameId: matchingGameId);
        var (puzzle2, oid2, start2, _) = await SeedPuzzleAndAttemptAsync(submittedGameId: otherGameId);

        DateTime rejectNowUtc = start1.AddMinutes(3);
        var clock = new TestTimeProvider(new DateTimeOffset(rejectNowUtc));

        char[] wrong = ValidSolution.ToCharArray();
        wrong[0] = '1';
        string wrongGrid = new string(wrong);

        // Case 1: SubmittedGameId == message GameId -> RejectedAtUtc MUST be set
        string body1 = Serialize(MakeMessage(puzzle1, oid1, matchingGameId, start1, start1.AddSeconds(60), 60, 60, grid: wrongGrid));
        await using (var db = fixture.CreateDbContext())
        {
            ProcessResult r1 = await new GameResultProcessor(db, clock).ProcessAsync(body1);
            Assert.Equal(ProcessOutcome.DeadLetter, r1.Outcome);
            Assert.Equal("wrong-solution", r1.Reason);
        }

        // Case 2: SubmittedGameId != message GameId -> RejectedAtUtc MUST stay null
        Guid differentMessageGameId = Guid.NewGuid();
        string body2 = Serialize(MakeMessage(puzzle2, oid2, differentMessageGameId, start2, start2.AddSeconds(60), 60, 60, grid: wrongGrid));
        await using (var db = fixture.CreateDbContext())
        {
            ProcessResult r2 = await new GameResultProcessor(db, clock).ProcessAsync(body2);
            Assert.Equal(ProcessOutcome.DeadLetter, r2.Outcome);
            Assert.Equal("wrong-solution", r2.Reason);
        }

        await using (var db = fixture.CreateDbContext())
        {
            DailyAttempt a1 = await db.DailyAttempts.AsNoTracking()
                .SingleAsync(a => a.DailyPuzzleId == puzzle1.Id && a.UserOid == oid1);
            Assert.Equal(rejectNowUtc, a1.RejectedAtUtc);

            DailyAttempt a2 = await db.DailyAttempts.AsNoTracking()
                .SingleAsync(a => a.DailyPuzzleId == puzzle2.Id && a.UserOid == oid2);
            Assert.Null(a2.RejectedAtUtc);
        }
    }

    private async Task<DailyPuzzle> SeedPuzzleOnlyAsync()
    {
        DateOnly date = NextDate();
        var puzzle = new DailyPuzzle
        {
            Id = Guid.CreateVersion7(BaseTime),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = ValidClues,
            Solution = ValidSolution,
            ClueCount = 28,
            BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
            CreatedAtUtc = BaseTime.UtcDateTime
        };

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);
        await db.SaveChangesAsync();
        return puzzle;
    }

    private async Task<(DailyPuzzle Puzzle, string UserOid, DateTime StartedAtUtc, Guid GameId)> SeedPuzzleAndAttemptAsync(
        Guid? submittedGameId = null)
    {
        DailyPuzzle puzzle = await SeedPuzzleOnlyAsync();
        string oid = $"proc-user-{Guid.NewGuid():N}";
        DateTime startedAtUtc = BaseTime.UtcDateTime;
        Guid gameId = submittedGameId ?? Guid.NewGuid();

        await using var db = fixture.CreateDbContext();
        await UserUpserter.UpsertAsync(db, oid, "ProcessorPlayer", startedAtUtc);
        db.DailyAttempts.Add(new DailyAttempt
        {
            DailyPuzzleId = puzzle.Id,
            UserOid = oid,
            StartedAtUtc = startedAtUtc,
            SubmittedGameId = gameId
        });
        await db.SaveChangesAsync();

        return (puzzle, oid, startedAtUtc, gameId);
    }

    private static GameResultMessage MakeMessage(
        DailyPuzzle puzzle,
        string oid,
        Guid gameId,
        DateTime startedAtUtc,
        DateTime submittedAtUtc,
        int serverElapsedSeconds,
        int clientSeconds,
        string? grid = null) =>
        new()
        {
            SchemaVersion = GameResultMessage.CurrentSchemaVersion,
            GameId = gameId,
            UserOid = oid,
            DisplayName = "ProcessorPlayer",
            DailyPuzzleId = puzzle.Id,
            PuzzleDate = puzzle.PuzzleDate.ToString("yyyy-MM-dd"),
            SubmittedGrid = grid ?? puzzle.Solution,
            StartedAtUtc = startedAtUtc,
            SubmittedAtUtc = submittedAtUtc,
            ServerElapsedSeconds = serverElapsedSeconds,
            ClientSeconds = clientSeconds
        };

    private static string Serialize(GameResultMessage message) =>
        JsonSerializer.Serialize(message, GameResultMessage.JsonOptions);

    private static DateOnly NextDate() =>
        new DateOnly(2032, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));
}
