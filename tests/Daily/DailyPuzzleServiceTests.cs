using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Tests.Data;
using LedgerSudoku.Tests.Fixtures;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

[Collection(LocalDbCollection.Name)]
public sealed class DailyPuzzleServiceTests(LocalDbFixture fixture)
{
    private const string SeededClues =
        "070015004000009010004362900300500271000000000200000300007106000013040096600050000";

    private const string SeededSolution =
        "972815634836479512154362987369584271781623459245791368497136825513248796628957143";

    private static readonly DateTimeOffset BaseTime = new(2031, 1, 1, 0, 0, 5, TimeSpan.Zero);
    private static int _nextDayOffset;

    [Fact]
    public async Task EnsureForDateAsync_CreatesExactTargetDifficultyAndUploadsMatchingArchive()
    {
        DateOnly date = NextDate();
        var archive = new InMemoryDailyArchiveStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new DailyPuzzleOptions
        {
            Difficulty = "Hard",
            CreateContainer = true,
            MaxGenerationAttempts = 20
        };

        DailyPuzzle created;
        await using (var db = fixture.CreateDbContext())
        {
            var service = new DailyPuzzleService(db, archive, options, clock);
            created = await service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(701)));
        }

        Assert.Equal(7, created.Id.Version);
        Assert.Equal(date, created.PuzzleDate);
        Assert.Equal("Hard", created.Difficulty);
        Assert.Equal(Difficulty.Hard, DifficultyGrader.Grade(GridFormat.Parse(created.Clues)));
        Assert.Equal(Board.CountClues(GridFormat.Parse(created.Clues)), created.ClueCount);
        Assert.Equal(BaseTime.UtcDateTime, created.CreatedAtUtc);

        string expectedBlobName = DailyArchivePaths.GetBlobName(date);
        Assert.Equal($"daily-archive/{expectedBlobName}", created.BlobArchivePath);
        Assert.Equal(1, archive.EnsureContainerCalls);
        Assert.Equal(1, archive.UploadCalls);

        DailyArchiveEntry? entry = archive.ReadEntry(expectedBlobName);
        Assert.NotNull(entry);
        Assert.Equal(1, entry.SchemaVersion);
        Assert.Equal(created.Id, entry.DailyPuzzleId);
        Assert.Equal(date.ToString("yyyy-MM-dd"), entry.Date);
        Assert.Equal(created.Difficulty, entry.Difficulty);
        Assert.Equal(created.ClueCount, entry.ClueCount);
        Assert.Equal(created.Clues, entry.Clues);
        Assert.Equal(created.Solution, entry.Solution);
        Assert.Equal(created.CreatedAtUtc, entry.CreatedAtUtc);

        string? rawJson = archive.GetRawJson(expectedBlobName);
        Assert.NotNull(rawJson);
        using JsonDocument doc = JsonDocument.Parse(rawJson);
        Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
        Assert.EndsWith("Z", doc.RootElement.GetProperty("createdAtUtc").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task EnsureForDateAsync_SecondCall_ReturnsSameRowWithoutGenerating()
    {
        DateOnly date = NextDate();
        var archive = new InMemoryDailyArchiveStore();
        var clock = new TestTimeProvider(BaseTime);

        DailyPuzzle first;
        await using (var db = fixture.CreateDbContext())
        {
            var service = new DailyPuzzleService(
                db,
                archive,
                new DailyPuzzleOptions { Difficulty = "Hard", CreateContainer = false },
                clock);
            first = await service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(702)));
        }

        Assert.Equal(0, archive.EnsureContainerCalls);

        // Second call with MaxGenerationAttempts = 0 proves nothing is generated when row exists
        clock.Advance(TimeSpan.FromHours(1));
        DailyPuzzle second;
        await using (var db = fixture.CreateDbContext())
        {
            var service = new DailyPuzzleService(
                db,
                archive,
                new DailyPuzzleOptions { Difficulty = "Hard", CreateContainer = false, MaxGenerationAttempts = 0 },
                clock);
            second = await service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(999)));
        }

        Assert.Equal(first.Id, second.Id);
        Assert.Equal(first.Clues, second.Clues);
        Assert.Equal(first.Solution, second.Solution);
        Assert.Equal(first.CreatedAtUtc, second.CreatedAtUtc);
        Assert.Equal(2, archive.UploadCalls);

        await using (var db = fixture.CreateDbContext())
        {
            int count = await db.DailyPuzzles.CountAsync(p => p.PuzzleDate == date);
            Assert.Equal(1, count);
        }
    }

    [Fact]
    public async Task EnsureForDateAsync_PreExistingRow_ReturnsAndArchivesSqlContent()
    {
        DateOnly date = NextDate();
        Guid preExistingId = Guid.CreateVersion7(BaseTime);
        string expectedBlobName = DailyArchivePaths.GetBlobName(date);

        await using (var db = fixture.CreateDbContext())
        {
            db.DailyPuzzles.Add(new DailyPuzzle
            {
                Id = preExistingId,
                PuzzleDate = date,
                Difficulty = "Hard",
                Clues = SeededClues,
                Solution = SeededSolution,
                ClueCount = 28,
                BlobArchivePath = $"daily-archive/{expectedBlobName}",
                CreatedAtUtc = BaseTime.UtcDateTime
            });
            await db.SaveChangesAsync();
        }

        var archive = new InMemoryDailyArchiveStore();
        var clock = new TestTimeProvider(BaseTime.AddHours(2));
        DailyPuzzle result;

        await using (var db = fixture.CreateDbContext())
        {
            var service = new DailyPuzzleService(
                db,
                archive,
                new DailyPuzzleOptions { Difficulty = "Hard", MaxGenerationAttempts = 0 },
                clock);
            result = await service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(703)));
        }

        Assert.Equal(preExistingId, result.Id);
        Assert.Equal(SeededClues, result.Clues);
        Assert.Equal(SeededSolution, result.Solution);

        DailyArchiveEntry? archived = archive.ReadEntry(expectedBlobName);
        Assert.NotNull(archived);
        Assert.Equal(preExistingId, archived.DailyPuzzleId);
        Assert.Equal(SeededClues, archived.Clues);
        Assert.Equal(SeededSolution, archived.Solution);
        Assert.Equal(BaseTime.UtcDateTime, archived.CreatedAtUtc);
    }

    [Fact]
    public async Task EnsureForDateAsync_MaxGenerationAttemptsZero_ThrowsAndInsertsNothing()
    {
        DateOnly date = NextDate();
        var archive = new InMemoryDailyArchiveStore();
        var clock = new TestTimeProvider(BaseTime);

        await using (var db = fixture.CreateDbContext())
        {
            var service = new DailyPuzzleService(
                db,
                archive,
                new DailyPuzzleOptions { Difficulty = "Hard", MaxGenerationAttempts = 0 },
                clock);

            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(704))));
        }

        Assert.Equal(0, archive.UploadCalls);
        await using (var db = fixture.CreateDbContext())
        {
            Assert.Null(await db.DailyPuzzles.AsNoTracking().SingleOrDefaultAsync(p => p.PuzzleDate == date));
        }
    }

    [Fact]
    public async Task EnsureForDateAsync_ReplyLostAfterInsert_ReturnsStoredRowAndUploadsArchive()
    {
        DateOnly date = NextDate();
        var archive = new InMemoryDailyArchiveStore();
        var lostReply = new LostReplyInterceptor("INSERT INTO [DailyPuzzles]");
        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.UseLedgerSqlServer(fixture.ConnectionString);
        builder.AddInterceptors(lostReply);

        DailyPuzzle result;
        await using (var db = new AppDbContext(builder.Options))
        {
            var service = new DailyPuzzleService(
                db,
                archive,
                new DailyPuzzleOptions { Difficulty = "Hard", MaxGenerationAttempts = 20 },
                new TestTimeProvider(BaseTime));

            // The insert was committed, so the automatic retry sends the same id and hits the primary key.
            result = await service.EnsureForDateAsync(date, new PuzzleGenerator(new Random(701)));
        }

        Assert.True(lostReply.ReplyWasLost);
        await using (var db = fixture.CreateDbContext())
        {
            DailyPuzzle stored = await db.DailyPuzzles.AsNoTracking().SingleAsync(p => p.PuzzleDate == date);
            Assert.Equal(stored.Id, result.Id);
        }

        DailyArchiveEntry? archived = archive.ReadEntry(DailyArchivePaths.GetBlobName(date));
        Assert.NotNull(archived);
        Assert.Equal(result.Id, archived.DailyPuzzleId);
        Assert.Equal(1, archive.UploadCalls);
    }

    private static DateOnly NextDate() =>
        new DateOnly(2031, 1, 1).AddDays(Interlocked.Increment(ref _nextDayOffset));
}
