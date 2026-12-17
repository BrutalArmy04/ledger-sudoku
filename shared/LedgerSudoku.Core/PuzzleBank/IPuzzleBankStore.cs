namespace LedgerSudoku.Core.PuzzleBank;

public interface IPuzzleBankStore
{
    Task EnsureContainerAsync(string containerName, CancellationToken ct = default);

    Task<IReadOnlyList<string>> ListBlobNamesAsync(string containerName, CancellationToken ct = default);

    Task<PuzzleManifest?> ReadManifestAsync(string containerName, CancellationToken ct = default);

    Task WriteManifestAsync(string containerName, PuzzleManifest manifest, CancellationToken ct = default);

    Task UploadPuzzleAsync(string containerName, string blobName, BankPuzzle puzzle, CancellationToken ct = default);

    Task<BankPuzzle?> DownloadPuzzleAsync(string containerName, string blobName, CancellationToken ct = default);

    Task<bool> DeleteBlobAsync(string containerName, string blobName, CancellationToken ct = default);
}
