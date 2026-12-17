using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.PuzzleBank;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Internal;
using Xunit;

namespace LedgerSudoku.Tests.PuzzleBank;

public sealed class PuzzleBankReaderTests
{
    private static readonly DateTimeOffset BaseTime = new(2026, 12, 15, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task GetRandomAsync_CachesManifestWithinTtlAndReloadsAfterExpiry()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        using var cache = CreateCache(clock);

        string container = PuzzleBankContainers.GetContainerName(Difficulty.Hard);
        BankPuzzle p1 = MakePuzzle(Difficulty.Hard, BaseTime);
        BankPuzzle p2 = MakePuzzle(Difficulty.Hard, BaseTime.AddSeconds(1));
        string b1 = PuzzleBankContainers.GetPuzzleBlobName(p1.PuzzleId);
        string b2 = PuzzleBankContainers.GetPuzzleBlobName(p2.PuzzleId);

        await store.UploadPuzzleAsync(container, b1, p1);
        await store.UploadPuzzleAsync(container, b2, p2);
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Hard,
            UpdatedAtUtc = BaseTime.UtcDateTime,
            Blobs = [b1, b2]
        });

        var options = new PuzzleBankOptions { CacheTtl = TimeSpan.FromMinutes(3) };
        var reader = new PuzzleBankReader(store, cache, options, new Random(42));

        BankPuzzle? first = await reader.GetRandomAsync(Difficulty.Hard);
        clock.Advance(TimeSpan.FromMinutes(2));
        BankPuzzle? second = await reader.GetRandomAsync(Difficulty.Hard);
        BankPuzzle? third = await reader.GetRandomAsync(Difficulty.Hard);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotNull(third);
        Assert.Equal(1, store.ReadManifestCalls);

        // Advance past 3-minute TTL -> manifest should be reloaded
        clock.Advance(TimeSpan.FromMinutes(2));
        BankPuzzle? fourth = await reader.GetRandomAsync(Difficulty.Hard);
        Assert.NotNull(fourth);
        Assert.Equal(2, store.ReadManifestCalls);
    }

    [Fact]
    public async Task GetRandomAsync_MissingBlob_EvictsReloadsOnceAndPicksAnotherBlob()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        using var cache = CreateCache(clock);

        string container = PuzzleBankContainers.GetContainerName(Difficulty.Expert);
        BankPuzzle p1 = MakePuzzle(Difficulty.Expert, BaseTime);
        BankPuzzle p2 = MakePuzzle(Difficulty.Expert, BaseTime.AddSeconds(1));
        BankPuzzle p3 = MakePuzzle(Difficulty.Expert, BaseTime.AddSeconds(2));
        string b1 = PuzzleBankContainers.GetPuzzleBlobName(p1.PuzzleId);
        string b2 = PuzzleBankContainers.GetPuzzleBlobName(p2.PuzzleId);
        string b3 = PuzzleBankContainers.GetPuzzleBlobName(p3.PuzzleId);

        await store.UploadPuzzleAsync(container, b1, p1);
        await store.UploadPuzzleAsync(container, b2, p2);
        await store.UploadPuzzleAsync(container, b3, p3);
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Expert,
            UpdatedAtUtc = BaseTime.UtcDateTime,
            Blobs = [b1, b2]
        });

        // Deterministic Random that always picks index 0 first
        var reader = new PuzzleBankReader(store, cache, new PuzzleBankOptions(), new FixedZeroRandom());

        // Warm cache (downloads b1)
        BankPuzzle? warm = await reader.GetRandomAsync(Difficulty.Expert);
        Assert.NotNull(warm);
        Assert.Equal(p1.PuzzleId, warm.PuzzleId);
        Assert.Equal(1, store.ReadManifestCalls);

        // Simulate b1 being deleted and manifest rotated to [b2, b3]
        Assert.True(store.RemoveRawBlob(container, b1));
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Expert,
            UpdatedAtUtc = BaseTime.AddMinutes(30).UtcDateTime,
            Blobs = [b2, b3]
        });

        // Next call hits cached manifest -> tries b1 (404) -> evicts -> reloads manifest -> picks b2
        BankPuzzle? recovered = await reader.GetRandomAsync(Difficulty.Expert);
        Assert.NotNull(recovered);
        Assert.Equal(p2.PuzzleId, recovered.PuzzleId);
        Assert.Equal(2, store.ReadManifestCalls);
    }

    [Fact]
    public async Task GetRandomAsync_MissingBlob_WhenRetryAlsoMissing_ReturnsNullWithoutExtraReloads()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        using var cache = CreateCache(clock);

        string container = PuzzleBankContainers.GetContainerName(Difficulty.Easy);
        string missing1 = PuzzleBankContainers.GetPuzzleBlobName(Guid.CreateVersion7(BaseTime));
        string missing2 = PuzzleBankContainers.GetPuzzleBlobName(Guid.CreateVersion7(BaseTime.AddSeconds(1)));

        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Easy,
            UpdatedAtUtc = BaseTime.UtcDateTime,
            Blobs = [missing1, missing2]
        });

        var reader = new PuzzleBankReader(store, cache, new PuzzleBankOptions(), new FixedZeroRandom());

        BankPuzzle? result = await reader.GetRandomAsync(Difficulty.Easy);

        Assert.Null(result);
        Assert.Equal(2, store.ReadManifestCalls); // initial load + single reload
        Assert.Equal(2, store.DownloadPuzzleCalls); // missing1 + missing2
    }

    [Fact]
    public async Task GetRandomAsync_MissingOrEmptyManifest_ReturnsNullAndDoesNotCache()
    {
        var store = new InMemoryPuzzleBankStore();
        var clock = new TestTimeProvider(BaseTime);
        using var cache = CreateCache(clock);
        var reader = new PuzzleBankReader(store, cache, new PuzzleBankOptions(), new Random(1));

        // Missing manifest -> null, not cached
        Assert.Null(await reader.GetRandomAsync(Difficulty.Master));
        Assert.Null(await reader.GetRandomAsync(Difficulty.Master));
        Assert.Equal(2, store.ReadManifestCalls);

        // Empty manifest -> null, not cached
        string container = PuzzleBankContainers.GetContainerName(Difficulty.Master);
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Master,
            UpdatedAtUtc = BaseTime.UtcDateTime,
            Blobs = []
        });

        Assert.Null(await reader.GetRandomAsync(Difficulty.Master));
        Assert.Null(await reader.GetRandomAsync(Difficulty.Master));
        Assert.Equal(4, store.ReadManifestCalls);

        // Once populated, next call immediately reads and returns the puzzle
        BankPuzzle puzzle = MakePuzzle(Difficulty.Master, BaseTime);
        string blobName = PuzzleBankContainers.GetPuzzleBlobName(puzzle.PuzzleId);
        await store.UploadPuzzleAsync(container, blobName, puzzle);
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Master,
            UpdatedAtUtc = BaseTime.UtcDateTime,
            Blobs = [blobName]
        });

        BankPuzzle? loaded = await reader.GetRandomAsync(Difficulty.Master);
        Assert.NotNull(loaded);
        Assert.Equal(puzzle.PuzzleId, loaded.PuzzleId);
        Assert.Equal(5, store.ReadManifestCalls);
    }

    private static BankPuzzle MakePuzzle(Difficulty difficulty, DateTimeOffset timestamp) =>
        new(
            PuzzleId: Guid.CreateVersion7(timestamp),
            Difficulty: difficulty,
            ClueCount: 30,
            Clues: new string('0', 81),
            Solution: new string('1', 81),
            GeneratedAtUtc: timestamp.UtcDateTime,
            GenerationMs: 12);

    private static MemoryCache CreateCache(TestTimeProvider clock) =>
        new(new MemoryCacheOptions { Clock = new TimeProviderSystemClock(clock) });

    private sealed class TimeProviderSystemClock(TimeProvider timeProvider) : ISystemClock
    {
        public DateTimeOffset UtcNow => timeProvider.GetUtcNow();
    }

    private sealed class FixedZeroRandom : Random
    {
        public override int Next(int maxValue) => 0;
    }
}
