using System.Text.Json;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Core.Daily;

public sealed class BlobDailyArchiveStore : IDailyArchiveStore
{
    public const string JsonContentType = "application/json";

    private readonly BlobServiceClient _serviceClient;

    public BlobDailyArchiveStore(BlobServiceClient serviceClient)
    {
        _serviceClient = serviceClient ?? throw new ArgumentNullException(nameof(serviceClient));
    }

    public async Task EnsureContainerAsync(CancellationToken ct = default)
    {
        BlobContainerClient container = _serviceClient.GetBlobContainerClient(DailyArchivePaths.ContainerName);
        await container.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task UploadAsync(string blobPath, DailyArchiveEntry entry, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobPath);
        ArgumentNullException.ThrowIfNull(entry);

        BlobClient blob = _serviceClient
            .GetBlobContainerClient(DailyArchivePaths.ContainerName)
            .GetBlobClient(blobPath);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(entry, BankPuzzle.JsonOptions);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = JsonContentType }
        };

        await blob.UploadAsync(BinaryData.FromBytes(payload), uploadOptions, ct).ConfigureAwait(false);
    }
}
