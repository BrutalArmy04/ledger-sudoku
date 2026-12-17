using System.Collections.Concurrent;
using System.Text.Json;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Tests.PuzzleBank;

public sealed class InMemoryPuzzleBankStore : IPuzzleBankStore
{
    private readonly ConcurrentDictionary<string, ConcurrentDictionary<string, byte[]>> _containers =
        new(StringComparer.Ordinal);

    private int _ensureContainerCalls;
    private int _listBlobNamesCalls;
    private int _readManifestCalls;
    private int _writeManifestCalls;
    private int _uploadPuzzleCalls;
    private int _downloadPuzzleCalls;
    private int _deleteBlobCalls;

    public int EnsureContainerCalls => Volatile.Read(ref _ensureContainerCalls);
    public int ListBlobNamesCalls => Volatile.Read(ref _listBlobNamesCalls);
    public int ReadManifestCalls => Volatile.Read(ref _readManifestCalls);
    public int WriteManifestCalls => Volatile.Read(ref _writeManifestCalls);
    public int UploadPuzzleCalls => Volatile.Read(ref _uploadPuzzleCalls);
    public int DownloadPuzzleCalls => Volatile.Read(ref _downloadPuzzleCalls);
    public int DeleteBlobCalls => Volatile.Read(ref _deleteBlobCalls);

    public Task EnsureContainerAsync(string containerName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _ensureContainerCalls);
        _containers.GetOrAdd(containerName, _ => new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal));
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> ListBlobNamesAsync(string containerName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _listBlobNamesCalls);
        if (!_containers.TryGetValue(containerName, out var blobs))
        {
            return Task.FromResult<IReadOnlyList<string>>([]);
        }

        IReadOnlyList<string> names = blobs.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray();
        return Task.FromResult(names);
    }

    public Task<PuzzleManifest?> ReadManifestAsync(string containerName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _readManifestCalls);
        if (!_containers.TryGetValue(containerName, out var blobs)
            || !blobs.TryGetValue(PuzzleBankContainers.ManifestBlobName, out byte[]? payload))
        {
            return Task.FromResult<PuzzleManifest?>(null);
        }

        PuzzleManifest? manifest = JsonSerializer.Deserialize<PuzzleManifest>(payload, BankPuzzle.JsonOptions);
        return Task.FromResult(manifest);
    }

    public Task WriteManifestAsync(string containerName, PuzzleManifest manifest, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _writeManifestCalls);
        var blobs = _containers.GetOrAdd(
            containerName,
            _ => new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal));

        blobs[PuzzleBankContainers.ManifestBlobName] =
            JsonSerializer.SerializeToUtf8Bytes(manifest, BankPuzzle.JsonOptions);
        return Task.CompletedTask;
    }

    public Task UploadPuzzleAsync(
        string containerName,
        string blobName,
        BankPuzzle puzzle,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _uploadPuzzleCalls);
        var blobs = _containers.GetOrAdd(
            containerName,
            _ => new ConcurrentDictionary<string, byte[]>(StringComparer.Ordinal));

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(puzzle, BankPuzzle.JsonOptions);
        if (!blobs.TryAdd(blobName, payload))
        {
            throw new InvalidOperationException(
                $"Blob '{blobName}' already exists in container '{containerName}'.");
        }

        return Task.CompletedTask;
    }

    public Task<BankPuzzle?> DownloadPuzzleAsync(
        string containerName,
        string blobName,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _downloadPuzzleCalls);
        if (!_containers.TryGetValue(containerName, out var blobs)
            || !blobs.TryGetValue(blobName, out byte[]? payload))
        {
            return Task.FromResult<BankPuzzle?>(null);
        }

        BankPuzzle? puzzle = JsonSerializer.Deserialize<BankPuzzle>(payload, BankPuzzle.JsonOptions);
        return Task.FromResult(puzzle);
    }

    public Task<bool> DeleteBlobAsync(string containerName, string blobName, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _deleteBlobCalls);
        if (!_containers.TryGetValue(containerName, out var blobs))
        {
            return Task.FromResult(false);
        }

        return Task.FromResult(blobs.TryRemove(blobName, out _));
    }

    public bool BlobExists(string containerName, string blobName) =>
        _containers.TryGetValue(containerName, out var blobs) && blobs.ContainsKey(blobName);

    public string? GetRawJson(string containerName, string blobName)
    {
        if (!_containers.TryGetValue(containerName, out var blobs)
            || !blobs.TryGetValue(blobName, out byte[]? payload))
        {
            return null;
        }

        return System.Text.Encoding.UTF8.GetString(payload);
    }

    public bool RemoveRawBlob(string containerName, string blobName) =>
        _containers.TryGetValue(containerName, out var blobs) && blobs.TryRemove(blobName, out _);
}
