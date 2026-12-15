using LedgerSudoku.Core.Engine;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LedgerSudoku.Core.PuzzleBank;

public sealed record TierRefillReport(
    Difficulty Difficulty,
    int Added,
    int Retired,
    int Deleted,
    int ActiveCount,
    int Deficit);

public sealed record RefillReport(
    IReadOnlyDictionary<Difficulty, TierRefillReport> Tiers,
    int Added,
    int Retired,
    int Deleted,
    int Discarded,
    int Generations,
    IReadOnlyDictionary<Difficulty, int> Deficit,
    long ElapsedMs);

/// <summary>
/// Refills and rotates all five puzzle bank tiers using two-phase deletion.
/// Invariant: the refill schedule interval must exceed <see cref="PuzzleBankOptions.CacheTtl"/>
/// so retired blobs remain downloadable until cached manifests expire.
/// </summary>
public sealed class PuzzleBankRefiller
{
    private readonly IPuzzleBankStore _store;
    private readonly PuzzleBankOptions _options;
    private readonly TimeProvider _timeProvider;

    [ActivatorUtilitiesConstructor]
    public PuzzleBankRefiller(
        IPuzzleBankStore store,
        IOptions<PuzzleBankOptions> options,
        TimeProvider? timeProvider = null)
        : this(
            store,
            (options ?? throw new ArgumentNullException(nameof(options))).Value,
            timeProvider)
    {
    }

    public PuzzleBankRefiller(
        IPuzzleBankStore store,
        PuzzleBankOptions options,
        TimeProvider? timeProvider = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _timeProvider = timeProvider ?? TimeProvider.System;

        ArgumentOutOfRangeException.ThrowIfNegative(_options.TargetPerDifficulty);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.RotatePerRun);
        ArgumentOutOfRangeException.ThrowIfNegative(_options.MaxGenerationsPerRun);
    }

    public async Task<RefillReport> RunAsync(PuzzleGenerator generator, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(generator);

        long runStart = _timeProvider.GetTimestamp();

        var states = new Dictionary<Difficulty, TierState>(PuzzleBankContainers.AllDifficulties.Count);
        var remainingNeed = new Dictionary<Difficulty, int>(PuzzleBankContainers.AllDifficulties.Count);

        // Steps (a), (b), (c): inspect every tier
        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            ct.ThrowIfCancellationRequested();

            string containerName = PuzzleBankContainers.GetContainerName(tier);
            if (_options.CreateContainers)
            {
                await _store.EnsureContainerAsync(containerName, ct).ConfigureAwait(false);
            }

            PuzzleManifest? prevManifest = await _store.ReadManifestAsync(containerName, ct).ConfigureAwait(false);
            IReadOnlyList<string> listedAll = await _store.ListBlobNamesAsync(containerName, ct).ConfigureAwait(false);

            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (string name in listedAll)
            {
                if (!string.Equals(name, PuzzleBankContainers.ManifestBlobName, StringComparison.Ordinal))
                {
                    listed.Add(name);
                }
            }

            var prevBlobs = new HashSet<string>(prevManifest?.Blobs ?? [], StringComparer.Ordinal);
            var prevRetired = new HashSet<string>(prevManifest?.Retired ?? [], StringComparer.Ordinal);

            var active = new List<string>();
            foreach (string name in prevBlobs)
            {
                if (listed.Contains(name))
                {
                    active.Add(name);
                }
            }

            var orphans = new List<string>();
            foreach (string name in listed)
            {
                if (!prevBlobs.Contains(name) && !prevRetired.Contains(name))
                {
                    orphans.Add(name);
                }
            }

            int target = _options.TargetPerDifficulty;
            int need = Math.Max(0, target - active.Count)
                + (active.Count >= target ? _options.RotatePerRun : 0);

            states[tier] = new TierState(containerName, active, orphans, prevRetired);
            remainingNeed[tier] = need;
        }

        // Step (d): generation loop across all tiers
        int generations = 0;
        int discarded = 0;

        while (generations < _options.MaxGenerationsPerRun)
        {
            ct.ThrowIfCancellationRequested();

            Difficulty? requestedTier = null;
            int maxNeed = 0;
            foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
            {
                int need = remainingNeed[tier];
                if (need > maxNeed)
                {
                    maxNeed = need;
                    requestedTier = tier;
                }
            }

            if (requestedTier is null)
            {
                break;
            }

            long genStart = _timeProvider.GetTimestamp();
            GeneratedPuzzle generated = generator.Generate(requestedTier.Value);
            long generationMs = Math.Max(0L, (long)_timeProvider.GetElapsedTime(genStart).TotalMilliseconds);
            DateTimeOffset now = _timeProvider.GetUtcNow();
            generations++;

            Difficulty gradedTier = generated.Difficulty;
            if (remainingNeed[gradedTier] > 0)
            {
                Guid puzzleId = Guid.CreateVersion7(now);
                string blobName = PuzzleBankContainers.GetPuzzleBlobName(puzzleId);
                var bankPuzzle = new BankPuzzle(
                    PuzzleId: puzzleId,
                    Difficulty: gradedTier,
                    ClueCount: generated.ClueCount,
                    Clues: GridFormat.Format(generated.Puzzle),
                    Solution: GridFormat.Format(generated.Solution),
                    GeneratedAtUtc: now.UtcDateTime,
                    GenerationMs: generationMs);

                states[gradedTier].PendingUploads.Add((blobName, bankPuzzle));
                remainingNeed[gradedTier]--;
            }
            else
            {
                discarded++;
            }
        }

        // Steps (e), (f), (g), (h): upload -> retire -> write manifest -> delete prev.retired
        var tierReports = new Dictionary<Difficulty, TierRefillReport>(PuzzleBankContainers.AllDifficulties.Count);
        var deficits = new Dictionary<Difficulty, int>(PuzzleBankContainers.AllDifficulties.Count);
        int totalAdded = 0;
        int totalRetired = 0;
        int totalDeleted = 0;

        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            ct.ThrowIfCancellationRequested();

            TierState state = states[tier];

            // (e) upload new blobs, add to active
            foreach (var (blobName, puzzle) in state.PendingUploads)
            {
                await _store.UploadPuzzleAsync(state.ContainerName, blobName, puzzle, ct).ConfigureAwait(false);
                state.Active.Add(blobName);
            }

            int added = state.PendingUploads.Count;

            // (f) sort active ordinal; retire oldest down to target; newRetired = those + orphans
            state.Active.Sort(StringComparer.Ordinal);

            var newRetiredSet = new HashSet<string>(state.Orphans, StringComparer.Ordinal);
            if (state.Active.Count > _options.TargetPerDifficulty)
            {
                int excess = state.Active.Count - _options.TargetPerDifficulty;
                for (int i = 0; i < excess; i++)
                {
                    newRetiredSet.Add(state.Active[i]);
                }

                state.Active.RemoveRange(0, excess);
            }

            var newRetired = new List<string>(newRetiredSet);
            newRetired.Sort(StringComparer.Ordinal);

            // (g) write manifest
            var manifest = new PuzzleManifest
            {
                SchemaVersion = PuzzleManifest.CurrentSchemaVersion,
                Difficulty = tier,
                UpdatedAtUtc = _timeProvider.GetUtcNow().UtcDateTime,
                Blobs = state.Active.ToArray(),
                Retired = newRetired
            };
            await _store.WriteManifestAsync(state.ContainerName, manifest, ct).ConfigureAwait(false);

            // (h) delete every name in prev.retired (missing is fine)
            var activeSet = new HashSet<string>(state.Active, StringComparer.Ordinal);
            int deleted = 0;
            foreach (string retiredBlob in state.PrevRetired)
            {
                if (activeSet.Contains(retiredBlob))
                {
                    continue;
                }

                if (await _store.DeleteBlobAsync(state.ContainerName, retiredBlob, ct).ConfigureAwait(false))
                {
                    deleted++;
                }
            }

            int deficit = remainingNeed[tier];
            deficits[tier] = deficit;
            tierReports[tier] = new TierRefillReport(
                Difficulty: tier,
                Added: added,
                Retired: newRetired.Count,
                Deleted: deleted,
                ActiveCount: state.Active.Count,
                Deficit: deficit);

            totalAdded += added;
            totalRetired += newRetired.Count;
            totalDeleted += deleted;
        }

        long elapsedMs = Math.Max(0L, (long)_timeProvider.GetElapsedTime(runStart).TotalMilliseconds);

        return new RefillReport(
            Tiers: tierReports,
            Added: totalAdded,
            Retired: totalRetired,
            Deleted: totalDeleted,
            Discarded: discarded,
            Generations: generations,
            Deficit: deficits,
            ElapsedMs: elapsedMs);
    }

    private sealed class TierState(
        string containerName,
        List<string> active,
        List<string> orphans,
        HashSet<string> prevRetired)
    {
        public string ContainerName { get; } = containerName;
        public List<string> Active { get; } = active;
        public List<string> Orphans { get; } = orphans;
        public HashSet<string> PrevRetired { get; } = prevRetired;
        public List<(string BlobName, BankPuzzle Puzzle)> PendingUploads { get; } = [];
    }
}
