using System.Globalization;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LedgerSudoku.Core.Daily;

public sealed class DailyPuzzleService
{
    private readonly AppDbContext _db;
    private readonly IDailyArchiveStore _archiveStore;
    private readonly DailyPuzzleOptions _options;
    private readonly Difficulty _targetDifficulty;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public DailyPuzzleService(
        AppDbContext db,
        IDailyArchiveStore archiveStore,
        IOptions<DailyPuzzleOptions> options,
        TimeProvider? timeProvider = null)
        : this(
            db,
            archiveStore,
            (options ?? throw new ArgumentNullException(nameof(options))).Value,
            timeProvider)
    {
    }

    public DailyPuzzleService(
        AppDbContext db,
        IDailyArchiveStore archiveStore,
        DailyPuzzleOptions options,
        TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _archiveStore = archiveStore ?? throw new ArgumentNullException(nameof(archiveStore));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? TimeProvider.System;

        _targetDifficulty = DifficultyExtensions.ParseDifficulty(_options.Difficulty);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MaxGenerationAttempts);
    }

    public async Task<DailyPuzzle?> GetForDateAsync(DateOnly date, CancellationToken ct = default) =>
        await _db.DailyPuzzles
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.PuzzleDate == date, ct)
            .ConfigureAwait(false);

    public async Task<DailyPuzzle> EnsureForDateAsync(
        DateOnly date,
        PuzzleGenerator generator,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(generator);

        DailyPuzzle? puzzle = await GetForDateAsync(date, ct).ConfigureAwait(false);
        if (puzzle is null)
        {
            GeneratedPuzzle generated = GenerateExactDifficulty(date, generator, ct);
            DateTimeOffset now = _timeProvider.GetUtcNow();

            var created = new DailyPuzzle
            {
                Id = Guid.CreateVersion7(now),
                PuzzleDate = date,
                Difficulty = generated.Difficulty.ToName(),
                Clues = GridFormat.Format(generated.Puzzle),
                Solution = GridFormat.Format(generated.Solution),
                ClueCount = generated.ClueCount,
                BlobArchivePath = DailyArchivePaths.GetBlobArchivePath(date),
                CreatedAtUtc = now.UtcDateTime
            };

            _db.DailyPuzzles.Add(created);
            try
            {
                await _db.SaveChangesAsync(ct).ConfigureAwait(false);
                puzzle = created;
            }
            catch (DbUpdateException ex) when (
                SqlExceptionHelper.IsUniqueViolation<DailyPuzzle>(ex, DailyConstants.DailyPuzzlesDateUniqueIndexName)
                || SqlExceptionHelper.IsUniqueViolation<DailyPuzzle>(ex, DailyConstants.DailyPuzzlesPrimaryKeyName))
            {
                _db.ChangeTracker.Clear();
                puzzle = await GetForDateAsync(date, ct).ConfigureAwait(false)
                    ?? throw new InvalidOperationException(
                        $"Daily puzzle for {date:yyyy-MM-dd} hit a unique violation but could not be re-read.");
            }
        }

        if (_options.CreateContainer)
        {
            await _archiveStore.EnsureContainerAsync(ct).ConfigureAwait(false);
        }

        var archiveEntry = new DailyArchiveEntry
        {
            SchemaVersion = DailyArchiveEntry.CurrentSchemaVersion,
            DailyPuzzleId = puzzle.Id,
            Date = puzzle.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Difficulty = puzzle.Difficulty,
            ClueCount = puzzle.ClueCount,
            Clues = puzzle.Clues,
            Solution = puzzle.Solution,
            CreatedAtUtc = puzzle.CreatedAtUtc
        };

        await _archiveStore.UploadAsync(
            DailyArchivePaths.GetBlobName(puzzle.PuzzleDate),
            archiveEntry,
            ct).ConfigureAwait(false);

        return puzzle;
    }

    private GeneratedPuzzle GenerateExactDifficulty(
        DateOnly date,
        PuzzleGenerator generator,
        CancellationToken ct)
    {
        for (int attempt = 0; attempt < _options.MaxGenerationAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            GeneratedPuzzle candidate = generator.Generate(_targetDifficulty);
            if (candidate.Difficulty == _targetDifficulty)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException(
            $"Failed to generate a '{_targetDifficulty.ToName()}' daily puzzle for {date:yyyy-MM-dd} within {_options.MaxGenerationAttempts} attempt(s).");
    }
}
