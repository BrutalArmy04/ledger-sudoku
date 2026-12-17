using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Users;
using LedgerSudoku.Tests.Fixtures;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class DailySchemaTests(LocalDbFixture fixture)
{
    private const string ValidClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string ValidSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static readonly DateTime NowUtc = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
    private static int _nextDayOffset = 1;

    [Fact]
    public async Task DailyPuzzle_BadCluesChar_RejectedByCheckConstraint()
    {
        var badClues = "x" + ValidClues[1..];
        var puzzle = MakePuzzle(NextDate(), clues: badClues);

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
        Assert.Contains("CK_DailyPuzzles_Clues", sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DailyPuzzle_ShortClues_RejectedByCheckConstraint()
    {
        var shortClues = ValidClues[..80]; // char(81) pads with trailing space -> fails NOT LIKE '%[^0-9]%'
        var puzzle = MakePuzzle(NextDate(), clues: shortClues);

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
        Assert.Contains("CK_DailyPuzzles_Clues", sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DailyPuzzle_BadSolutionChar_RejectedByCheckConstraint()
    {
        var badSolution = "0" + ValidSolution[1..]; // '0' is not allowed in Solution (1-9 only)
        var puzzle = MakePuzzle(NextDate(), solution: badSolution);

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
        Assert.Contains("CK_DailyPuzzles_Solution", sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DailyPuzzle_SuperscriptDigitInClues_Rejected()
    {
        var badClues = "\u00B2" + ValidClues[1..]; // '²' (superscript 2)
        var puzzle = MakePuzzle(NextDate(), clues: badClues);

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
        Assert.Contains("CK_DailyPuzzles_Clues", sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DailyPuzzle_SuperscriptDigitInSolution_Rejected()
    {
        var badSolution = "\u00B3" + ValidSolution[1..]; // '³' (superscript 3)
        var puzzle = MakePuzzle(NextDate(), solution: badSolution);

        await using var db = fixture.CreateDbContext();
        db.DailyPuzzles.Add(puzzle);

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
        Assert.Contains("CK_DailyPuzzles_Solution", sqlEx.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task DailyPuzzle_DuplicatePuzzleDate_RejectedAndRecognisedBySqlExceptionHelper()
    {
        DateOnly date = NextDate();

        await using (var db = fixture.CreateDbContext())
        {
            db.DailyPuzzles.Add(MakePuzzle(date));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateDbContext())
        {
            db.DailyPuzzles.Add(MakePuzzle(date));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(
                SqlExceptionHelper.IsUniqueViolation<DailyPuzzle>(ex, DailyConstants.DailyPuzzlesDateUniqueIndexName));
        }
    }

    [Fact]
    public async Task DailyScore_DuplicatePuzzleAndUser_RejectedByUniqueIndex()
    {
        string oid = $"daily-schema-user-{Guid.NewGuid():N}";
        DailyPuzzle puzzle = MakePuzzle(NextDate());

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "SchemaUser", NowUtc);
            db.DailyPuzzles.Add(puzzle);
            db.DailyScores.Add(MakeScore(puzzle.Id, oid, Guid.NewGuid()));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateDbContext())
        {
            db.DailyScores.Add(MakeScore(puzzle.Id, oid, Guid.NewGuid()));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(
                SqlExceptionHelper.IsUniqueViolation<DailyScore>(ex, DailyConstants.DailyScoresPuzzleUserUniqueIndexName));
        }
    }

    [Fact]
    public async Task DailyScore_DuplicateGameId_RejectedByUniqueIndex()
    {
        string oid1 = $"daily-schema-u1-{Guid.NewGuid():N}";
        string oid2 = $"daily-schema-u2-{Guid.NewGuid():N}";
        DailyPuzzle puzzle = MakePuzzle(NextDate());
        Guid sharedGameId = Guid.NewGuid();

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid1, "UserOne", NowUtc);
            await UserUpserter.UpsertAsync(db, oid2, "UserTwo", NowUtc);
            db.DailyPuzzles.Add(puzzle);
            db.DailyScores.Add(MakeScore(puzzle.Id, oid1, sharedGameId));
            await db.SaveChangesAsync();
        }

        await using (var db = fixture.CreateDbContext())
        {
            db.DailyScores.Add(MakeScore(puzzle.Id, oid2, sharedGameId));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.True(
                SqlExceptionHelper.IsUniqueViolation<DailyScore>(ex, DailyConstants.DailyScoresGameIdUniqueIndexName));
        }
    }

    [Fact]
    public async Task Game_MissingDailyPuzzleForeignKey_RejectedByForeignKeyConstraint()
    {
        string oid = $"daily-schema-fk-{Guid.NewGuid():N}";

        await using (var db = fixture.CreateDbContext())
        {
            await UserUpserter.UpsertAsync(db, oid, "FkUser", NowUtc);
        }

        await using (var db = fixture.CreateDbContext())
        {
            db.Games.Add(new Game
            {
                Id = Guid.NewGuid(),
                UserOid = oid,
                Difficulty = "Hard",
                Result = GameConstants.ResultWon,
                StartedAtUtc = NowUtc,
                FinishedAtUtc = NowUtc.AddSeconds(120),
                Seconds = 120,
                Mistakes = 0,
                HintsUsed = 0,
                DailyPuzzleId = Guid.NewGuid(), // does not exist in DailyPuzzles
                ReceivedAtUtc = NowUtc
            });

            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            var sqlEx = Assert.IsType<SqlException>(ex.InnerException);
            Assert.Contains(DailyConstants.GamesDailyPuzzleForeignKeyName, sqlEx.Message, StringComparison.OrdinalIgnoreCase);
        }
    }

    private static DateOnly NextDate() =>
        new DateOnly(2027, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));

    private static DailyPuzzle MakePuzzle(
        DateOnly date,
        string? clues = null,
        string? solution = null) =>
        new()
        {
            Id = Guid.NewGuid(),
            PuzzleDate = date,
            Difficulty = "Hard",
            Clues = clues ?? ValidClues,
            Solution = solution ?? ValidSolution,
            ClueCount = 28,
            BlobArchivePath = $"daily-archive/{date:yyyy}/{date:MM}/{date:yyyy-MM-dd}.json",
            CreatedAtUtc = NowUtc
        };

    private static DailyScore MakeScore(Guid puzzleId, string oid, Guid gameId) =>
        new()
        {
            Id = Guid.NewGuid(),
            GameId = gameId,
            DailyPuzzleId = puzzleId,
            UserOid = oid,
            ServerElapsedSeconds = 180,
            ClientSeconds = 175,
            SubmittedAtUtc = NowUtc.AddSeconds(180),
            VerifiedAtUtc = NowUtc.AddSeconds(181)
        };
}
