using System.Text.Json;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.PuzzleBank;
using Xunit;

namespace LedgerSudoku.Tests.PuzzleBank;

public sealed class PuzzleBankRefillerTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task RunAsync_EmptyBank_FillsEveryTierToTargetAndGradesMatchContainer()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new PuzzleBankOptions
        {
            TargetPerDifficulty = 3,
            RotatePerRun = 1,
            MaxGenerationsPerRun = 200,
            CreateContainers = true
        };
        var refiller = new PuzzleBankRefiller(store, options, clock);
        var generator = new PuzzleGenerator(new Random(101));

        RefillReport report = await refiller.RunAsync(generator);

        Assert.Equal(5, store.EnsureContainerCalls);
        Assert.Equal(15, report.Added);
        Assert.Equal(0, report.Retired);
        Assert.Equal(0, report.Deleted);
        Assert.True(report.Generations >= 15);
        Assert.Equal(report.Added + report.Discarded, report.Generations);

        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            Assert.Equal(0, report.Deficit[tier]);
            Assert.Equal(3, report.Tiers[tier].Added);
            Assert.Equal(3, report.Tiers[tier].ActiveCount);

            string container = PuzzleBankContainers.GetContainerName(tier);
            PuzzleManifest? manifest = await store.ReadManifestAsync(container);
            Assert.NotNull(manifest);
            Assert.Equal(PuzzleManifest.CurrentSchemaVersion, manifest.SchemaVersion);
            Assert.Equal(tier, manifest.Difficulty);
            Assert.Equal(BaseTime.UtcDateTime, manifest.UpdatedAtUtc);
            Assert.Equal(DateTimeKind.Utc, manifest.UpdatedAtUtc.Kind);
            Assert.Equal(3, manifest.Blobs.Count);
            Assert.Empty(manifest.Retired);
            Assert.Equal(manifest.Blobs.OrderBy(b => b, StringComparer.Ordinal).ToArray(), manifest.Blobs);

            foreach (string blobName in manifest.Blobs)
            {
                BankPuzzle? puzzle = await store.DownloadPuzzleAsync(container, blobName);
                Assert.NotNull(puzzle);
                Assert.Equal(tier, puzzle.Difficulty);
                Assert.Equal(PuzzleBankContainers.GetPuzzleBlobName(puzzle.PuzzleId), blobName);
                Assert.Equal(7, puzzle.PuzzleId.Version);
                Assert.Equal(BaseTime.UtcDateTime, puzzle.GeneratedAtUtc);
                Assert.Equal(DateTimeKind.Utc, puzzle.GeneratedAtUtc.Kind);
                Assert.True(puzzle.GenerationMs >= 0);

                int[] clues = GridFormat.Parse(puzzle.Clues);
                int[] solution = GridFormat.Parse(puzzle.Solution);
                Assert.Equal(tier, DifficultyGrader.Grade(clues));
                Assert.Equal(Board.CountClues(clues), puzzle.ClueCount);
                Assert.Equal(1, BacktrackingSolver.CountSolutions(clues, 2));
                Assert.True(Board.IsComplete(solution));
                Assert.False(Board.HasConflicts(solution));
            }
        }

        // Verify JSON contract on stored manifest & puzzle (camelCase, exact difficulty name, UTC Z)
        string hardContainer = PuzzleBankContainers.GetContainerName(Difficulty.Hard);
        string? rawManifest = store.GetRawJson(hardContainer, PuzzleBankContainers.ManifestBlobName);
        Assert.NotNull(rawManifest);
        using (JsonDocument doc = JsonDocument.Parse(rawManifest))
        {
            Assert.Equal(1, doc.RootElement.GetProperty("schemaVersion").GetInt32());
            Assert.Equal("Hard", doc.RootElement.GetProperty("difficulty").GetString());
            Assert.EndsWith("Z", doc.RootElement.GetProperty("updatedAtUtc").GetString(), StringComparison.Ordinal);
            Assert.Equal(3, doc.RootElement.GetProperty("blobs").GetArrayLength());
            Assert.Equal(0, doc.RootElement.GetProperty("retired").GetArrayLength());
        }

        PuzzleManifest hardManifest = (await store.ReadManifestAsync(hardContainer))!;
        string? rawPuzzle = store.GetRawJson(hardContainer, hardManifest.Blobs[0]);
        Assert.NotNull(rawPuzzle);
        using (JsonDocument doc = JsonDocument.Parse(rawPuzzle))
        {
            Assert.Equal("Hard", doc.RootElement.GetProperty("difficulty").GetString());
            Assert.EndsWith("Z", doc.RootElement.GetProperty("generatedAtUtc").GetString(), StringComparison.Ordinal);
            Assert.True(doc.RootElement.TryGetProperty("puzzleId", out _));
            Assert.True(doc.RootElement.TryGetProperty("clueCount", out _));
            Assert.True(doc.RootElement.TryGetProperty("clues", out _));
            Assert.True(doc.RootElement.TryGetProperty("solution", out _));
            Assert.True(doc.RootElement.TryGetProperty("generationMs", out _));
        }
    }

    [Fact]
    public async Task RunAsync_FullBank_RotatesExactlyRotatePerRunAndKeepsRetiredUntilNextRun()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new PuzzleBankOptions
        {
            TargetPerDifficulty = 3,
            RotatePerRun = 1,
            MaxGenerationsPerRun = 200,
            CreateContainers = false
        };
        var refiller = new PuzzleBankRefiller(store, options, clock);

        // Run 1: fill empty bank
        await refiller.RunAsync(new PuzzleGenerator(new Random(201)));
        Assert.Equal(0, store.EnsureContainerCalls);

        var run1BlobsByTier = new Dictionary<Difficulty, IReadOnlyList<string>>();
        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            string container = PuzzleBankContainers.GetContainerName(tier);
            run1BlobsByTier[tier] = (await store.ReadManifestAsync(container))!.Blobs;
        }

        // Run 2 (30 min later): rotate 1 per tier; retired blobs must STILL exist
        clock.Advance(TimeSpan.FromMinutes(30));
        RefillReport run2Report = await refiller.RunAsync(new PuzzleGenerator(new Random(202)));

        Assert.Equal(5, run2Report.Added);
        Assert.Equal(5, run2Report.Retired);
        Assert.Equal(0, run2Report.Deleted);

        var run2RetiredByTier = new Dictionary<Difficulty, string>();
        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            Assert.Equal(0, run2Report.Deficit[tier]);
            Assert.Equal(1, run2Report.Tiers[tier].Added);
            Assert.Equal(1, run2Report.Tiers[tier].Retired);
            Assert.Equal(0, run2Report.Tiers[tier].Deleted);
            Assert.Equal(3, run2Report.Tiers[tier].ActiveCount);

            string container = PuzzleBankContainers.GetContainerName(tier);
            PuzzleManifest manifest = (await store.ReadManifestAsync(container))!;
            Assert.Equal(3, manifest.Blobs.Count);
            Assert.Single(manifest.Retired);

            string expectedRetired = run1BlobsByTier[tier][0]; // oldest (smallest ordinal name)
            Assert.Equal(expectedRetired, manifest.Retired[0]);
            Assert.DoesNotContain(expectedRetired, manifest.Blobs);
            Assert.True(store.BlobExists(container, expectedRetired));
            run2RetiredByTier[tier] = expectedRetired;
        }

        // Run 3 (30 min later): deletes previous retired; newly retired still exists
        clock.Advance(TimeSpan.FromMinutes(30));
        RefillReport run3Report = await refiller.RunAsync(new PuzzleGenerator(new Random(203)));

        Assert.Equal(5, run3Report.Added);
        Assert.Equal(5, run3Report.Retired);
        Assert.Equal(5, run3Report.Deleted);

        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            string container = PuzzleBankContainers.GetContainerName(tier);
            PuzzleManifest manifest = (await store.ReadManifestAsync(container))!;

            Assert.Equal(1, run3Report.Tiers[tier].Deleted);
            Assert.False(store.BlobExists(container, run2RetiredByTier[tier]));
            Assert.Single(manifest.Retired);
            Assert.True(store.BlobExists(container, manifest.Retired[0]));
        }
    }

    [Fact]
    public async Task RunAsync_OrphansMoveToRetiredAndAreDeletedOnNextRun()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new PuzzleBankOptions
        {
            TargetPerDifficulty = 2,
            RotatePerRun = 0,
            MaxGenerationsPerRun = 200
        };
        var refiller = new PuzzleBankRefiller(store, options, clock);

        // Run 1: fill bank
        await refiller.RunAsync(new PuzzleGenerator(new Random(301)));

        // Inject an orphan blob directly into puzzles-medium (not in manifest.Blobs or manifest.Retired)
        string container = PuzzleBankContainers.GetContainerName(Difficulty.Medium);
        Guid orphanId = Guid.CreateVersion7(BaseTime.AddMinutes(5));
        string orphanName = PuzzleBankContainers.GetPuzzleBlobName(orphanId);
        var orphanPuzzle = new BankPuzzle(
            orphanId,
            Difficulty.Medium,
            32,
            new string('0', 81),
            new string('1', 81),
            BaseTime.UtcDateTime,
            10);
        await store.UploadPuzzleAsync(container, orphanName, orphanPuzzle);

        // Run 2: orphan moves to retired and is NOT yet deleted
        clock.Advance(TimeSpan.FromMinutes(30));
        RefillReport run2 = await refiller.RunAsync(new PuzzleGenerator(new Random(302)));

        PuzzleManifest manifestAfterRun2 = (await store.ReadManifestAsync(container))!;
        Assert.Equal(0, run2.Added);
        Assert.Equal(1, run2.Retired);
        Assert.Equal(0, run2.Deleted);
        Assert.DoesNotContain(orphanName, manifestAfterRun2.Blobs);
        Assert.Contains(orphanName, manifestAfterRun2.Retired);
        Assert.True(store.BlobExists(container, orphanName));

        // Run 3: orphan is deleted from storage and removed from manifest.Retired
        clock.Advance(TimeSpan.FromMinutes(30));
        RefillReport run3 = await refiller.RunAsync(new PuzzleGenerator(new Random(303)));

        PuzzleManifest manifestAfterRun3 = (await store.ReadManifestAsync(container))!;
        Assert.Equal(1, run3.Deleted);
        Assert.Empty(manifestAfterRun3.Retired);
        Assert.False(store.BlobExists(container, orphanName));
    }

    [Fact]
    public async Task RunAsync_MaxGenerationsPerRun_StopsAndReportsDeficit()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new PuzzleBankOptions
        {
            TargetPerDifficulty = 3,
            RotatePerRun = 1,
            MaxGenerationsPerRun = 4
        };
        var refiller = new PuzzleBankRefiller(store, options, clock);

        RefillReport report = await refiller.RunAsync(new PuzzleGenerator(new Random(401)));

        Assert.Equal(4, report.Generations);
        Assert.Equal(4, report.Added + report.Discarded);
        int totalDeficit = report.Deficit.Values.Sum();
        Assert.Equal(15 - report.Added, totalDeficit);
        Assert.True(totalDeficit >= 11);
        Assert.Contains(report.Deficit.Values, d => d > 0);
    }

    [Fact]
    public async Task RunAsync_OffTierGenerationsWhenOtherTiersFull_CountsDiscarded()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);

        // First fill all 5 tiers to target=2 with rotate=0 so Easy..Expert need 0 puzzles
        var fillOptions = new PuzzleBankOptions
        {
            TargetPerDifficulty = 2,
            RotatePerRun = 0,
            MaxGenerationsPerRun = 200
        };
        await new PuzzleBankRefiller(store, fillOptions, clock).RunAsync(new PuzzleGenerator(new Random(501)));

        // Remove all blobs from Master only so ONLY Master has need > 0;
        // requesting Master with a small budget will occasionally grade as Expert/Hard -> discarded.
        string masterContainer = PuzzleBankContainers.GetContainerName(Difficulty.Master);
        PuzzleManifest masterManifest = (await store.ReadManifestAsync(masterContainer))!;
        foreach (string blob in masterManifest.Blobs)
        {
            store.RemoveRawBlob(masterContainer, blob);
        }

        clock.Advance(TimeSpan.FromMinutes(30));
        var masterOnlyOptions = new PuzzleBankOptions
        {
            TargetPerDifficulty = 2,
            RotatePerRun = 0,
            MaxGenerationsPerRun = 50
        };
        // Find a deterministic seed where generating Master yields at least one off-tier puzzle first
        int seedWithOffTier = FindSeedWithOffTierMaster();
        RefillReport report = await new PuzzleBankRefiller(store, masterOnlyOptions, clock)
            .RunAsync(new PuzzleGenerator(new Random(seedWithOffTier)));

        Assert.True(report.Discarded > 0, $"Expected at least 1 discarded puzzle, got {report.Discarded}.");
        Assert.Equal(report.Added + report.Discarded, report.Generations);
    }

    [Fact]
    public async Task RunAsync_ManifestNeverListsMissingBlob()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        var options = new PuzzleBankOptions
        {
            TargetPerDifficulty = 3,
            RotatePerRun = 1,
            MaxGenerationsPerRun = 200
        };
        var refiller = new PuzzleBankRefiller(store, options, clock);

        // Run 1: fill bank
        await refiller.RunAsync(new PuzzleGenerator(new Random(601)));

        // Externally delete one active blob from Easy and one from Hard
        string easyContainer = PuzzleBankContainers.GetContainerName(Difficulty.Easy);
        string deletedEasy = (await store.ReadManifestAsync(easyContainer))!.Blobs[0];
        Assert.True(store.RemoveRawBlob(easyContainer, deletedEasy));

        string hardContainer = PuzzleBankContainers.GetContainerName(Difficulty.Hard);
        string deletedHard = (await store.ReadManifestAsync(hardContainer))!.Blobs[1];
        Assert.True(store.RemoveRawBlob(hardContainer, deletedHard));

        // Run 2: refiller drops missing blobs, refills to target, and writes clean manifests
        clock.Advance(TimeSpan.FromMinutes(30));
        await refiller.RunAsync(new PuzzleGenerator(new Random(602)));

        foreach (Difficulty tier in PuzzleBankContainers.AllDifficulties)
        {
            string container = PuzzleBankContainers.GetContainerName(tier);
            PuzzleManifest manifest = (await store.ReadManifestAsync(container))!;
            Assert.Equal(3, manifest.Blobs.Count);
            foreach (string blobName in manifest.Blobs)
            {
                Assert.True(
                    store.BlobExists(container, blobName),
                    $"Manifest for {tier} listed missing blob '{blobName}'.");
            }
        }

        Assert.DoesNotContain(deletedEasy, (await store.ReadManifestAsync(easyContainer))!.Blobs);
        Assert.DoesNotContain(deletedHard, (await store.ReadManifestAsync(hardContainer))!.Blobs);
    }

    private static int FindSeedWithOffTierMaster()
    {
        for (int seed = 1; seed <= 200; seed++)
        {
            var gen = new PuzzleGenerator(new Random(seed));
            if (gen.Generate(Difficulty.Master).Difficulty != Difficulty.Master)
            {
                return seed;
            }
        }

        throw new InvalidOperationException("Could not find a seed producing an off-tier Master puzzle.");
    }
}
