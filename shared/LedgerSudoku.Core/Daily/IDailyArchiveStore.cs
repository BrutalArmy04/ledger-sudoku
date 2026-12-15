namespace LedgerSudoku.Core.Daily;

public interface IDailyArchiveStore
{
    Task EnsureContainerAsync(CancellationToken ct = default);

    Task UploadAsync(string blobPath, DailyArchiveEntry entry, CancellationToken ct = default);
}
