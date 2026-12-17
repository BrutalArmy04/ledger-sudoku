using LedgerSudoku.Core.Engine;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace LedgerSudoku.Core.PuzzleBank;

public sealed class PuzzleBankReader
{
    private readonly IPuzzleBankStore _store;
    private readonly IMemoryCache _cache;
    private readonly PuzzleBankOptions _options;
    private readonly Random _random;

    [ActivatorUtilitiesConstructor]
    public PuzzleBankReader(
        IPuzzleBankStore store,
        IMemoryCache cache,
        IOptions<PuzzleBankOptions> options,
        Random? random = null)
        : this(
            store,
            cache,
            (options ?? throw new ArgumentNullException(nameof(options))).Value,
            random)
    {
    }

    public PuzzleBankReader(
        IPuzzleBankStore store,
        IMemoryCache cache,
        PuzzleBankOptions options,
        Random? random = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _random = random ?? Random.Shared;

        if (_options.CacheTtl <= TimeSpan.Zero)
        {
            throw new ArgumentOutOfRangeException(
                nameof(options),
                _options.CacheTtl,
                "CacheTtl must be positive.");
        }
    }

    public async Task<BankPuzzle?> GetRandomAsync(Difficulty difficulty, CancellationToken ct = default)
    {
        string containerName = PuzzleBankContainers.GetContainerName(difficulty);
        string cacheKey = GetCacheKey(containerName);

        PuzzleManifest? manifest = await GetOrLoadManifestAsync(containerName, cacheKey, ct).ConfigureAwait(false);
        if (manifest is null || manifest.Blobs.Count == 0)
        {
            return null;
        }

        string firstBlobName = manifest.Blobs[_random.Next(manifest.Blobs.Count)];
        BankPuzzle? puzzle = await _store.DownloadPuzzleAsync(containerName, firstBlobName, ct).ConfigureAwait(false);
        if (puzzle is not null)
        {
            return puzzle;
        }

        // 404 recovery: evict cached manifest, reload once, pick a different blob name, try once more.
        _cache.Remove(cacheKey);
        PuzzleManifest? reloaded = await LoadAndCacheManifestAsync(containerName, cacheKey, ct).ConfigureAwait(false);
        if (reloaded is null || reloaded.Blobs.Count == 0)
        {
            return null;
        }

        var alternatives = new List<string>(reloaded.Blobs.Count);
        foreach (string blobName in reloaded.Blobs)
        {
            if (!string.Equals(blobName, firstBlobName, StringComparison.Ordinal))
            {
                alternatives.Add(blobName);
            }
        }

        if (alternatives.Count == 0)
        {
            return null;
        }

        string secondBlobName = alternatives[_random.Next(alternatives.Count)];
        return await _store.DownloadPuzzleAsync(containerName, secondBlobName, ct).ConfigureAwait(false);
    }

    private async Task<PuzzleManifest?> GetOrLoadManifestAsync(
        string containerName,
        string cacheKey,
        CancellationToken ct)
    {
        if (_cache.TryGetValue(cacheKey, out PuzzleManifest? cached)
            && cached is not null
            && cached.Blobs.Count > 0)
        {
            return cached;
        }

        return await LoadAndCacheManifestAsync(containerName, cacheKey, ct).ConfigureAwait(false);
    }

    private async Task<PuzzleManifest?> LoadAndCacheManifestAsync(
        string containerName,
        string cacheKey,
        CancellationToken ct)
    {
        PuzzleManifest? manifest = await _store.ReadManifestAsync(containerName, ct).ConfigureAwait(false);
        if (manifest is null || manifest.Blobs.Count == 0)
        {
            return null;
        }

        _cache.Set(cacheKey, manifest, new MemoryCacheEntryOptions
        {
            AbsoluteExpirationRelativeToNow = _options.CacheTtl
        });

        return manifest;
    }

    private static string GetCacheKey(string containerName) => $"puzzle-bank:manifest:{containerName}";
}
