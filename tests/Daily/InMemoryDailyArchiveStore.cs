using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Tests.Daily;

public sealed class InMemoryDailyArchiveStore : IDailyArchiveStore
{
    private readonly ConcurrentDictionary<string, byte[]> _blobs = new(StringComparer.Ordinal);
    private int _ensureContainerCalls;
    private int _uploadCalls;

    public int EnsureContainerCalls => Volatile.Read(ref _ensureContainerCalls);
    public int UploadCalls => Volatile.Read(ref _uploadCalls);

    public Task EnsureContainerAsync(CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _ensureContainerCalls);
        return Task.CompletedTask;
    }

    public Task UploadAsync(string blobPath, DailyArchiveEntry entry, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        Interlocked.Increment(ref _uploadCalls);
        _blobs[blobPath] = JsonSerializer.SerializeToUtf8Bytes(entry, BankPuzzle.JsonOptions);
        return Task.CompletedTask;
    }

    public DailyArchiveEntry? ReadEntry(string blobPath) =>
        _blobs.TryGetValue(blobPath, out byte[]? payload)
            ? JsonSerializer.Deserialize<DailyArchiveEntry>(payload, BankPuzzle.JsonOptions)
            : null;

    public string? GetRawJson(string blobPath) =>
        _blobs.TryGetValue(blobPath, out byte[]? payload)
            ? Encoding.UTF8.GetString(payload)
            : null;
}
