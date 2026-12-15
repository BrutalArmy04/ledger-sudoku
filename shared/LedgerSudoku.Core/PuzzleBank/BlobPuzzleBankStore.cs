using System.Text.Json;
using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;

namespace LedgerSudoku.Core.PuzzleBank;

public sealed class BlobPuzzleBankStore : IPuzzleBankStore
{
    public const string JsonContentType = "application/json";

    private readonly BlobServiceClient _serviceClient;

    public BlobPuzzleBankStore(BlobServiceClient serviceClient)
    {
        _serviceClient = serviceClient ?? throw new ArgumentNullException(nameof(serviceClient));
    }

    public async Task EnsureContainerAsync(string containerName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        BlobContainerClient container = _serviceClient.GetBlobContainerClient(containerName);
        await container.CreateIfNotExistsAsync(cancellationToken: ct).ConfigureAwait(false);
    }

    public async Task<IReadOnlyList<string>> ListBlobNamesAsync(string containerName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        BlobContainerClient container = _serviceClient.GetBlobContainerClient(containerName);
        var names = new List<string>();

        try
        {
            await foreach (BlobItem item in container.GetBlobsAsync(cancellationToken: ct).ConfigureAwait(false))
            {
                names.Add(item.Name);
            }
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return [];
        }

        return names;
    }

    public async Task<PuzzleManifest?> ReadManifestAsync(string containerName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        return await DownloadJsonAsync<PuzzleManifest>(
            containerName,
            PuzzleBankContainers.ManifestBlobName,
            ct).ConfigureAwait(false);
    }

    public async Task WriteManifestAsync(string containerName, PuzzleManifest manifest, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        ArgumentNullException.ThrowIfNull(manifest);

        BlobClient blob = _serviceClient
            .GetBlobContainerClient(containerName)
            .GetBlobClient(PuzzleBankContainers.ManifestBlobName);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(manifest, BankPuzzle.JsonOptions);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = JsonContentType }
        };

        await blob.UploadAsync(BinaryData.FromBytes(payload), uploadOptions, ct).ConfigureAwait(false);
    }

    public async Task UploadPuzzleAsync(
        string containerName,
        string blobName,
        BankPuzzle puzzle,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);
        ArgumentNullException.ThrowIfNull(puzzle);

        BlobClient blob = _serviceClient
            .GetBlobContainerClient(containerName)
            .GetBlobClient(blobName);

        byte[] payload = JsonSerializer.SerializeToUtf8Bytes(puzzle, BankPuzzle.JsonOptions);
        var uploadOptions = new BlobUploadOptions
        {
            HttpHeaders = new BlobHttpHeaders { ContentType = JsonContentType },
            Conditions = new BlobRequestConditions { IfNoneMatch = ETag.All }
        };

        await blob.UploadAsync(BinaryData.FromBytes(payload), uploadOptions, ct).ConfigureAwait(false);
    }

    public async Task<BankPuzzle?> DownloadPuzzleAsync(
        string containerName,
        string blobName,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);
        return await DownloadJsonAsync<BankPuzzle>(containerName, blobName, ct).ConfigureAwait(false);
    }

    public async Task<bool> DeleteBlobAsync(string containerName, string blobName, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(containerName);
        ArgumentException.ThrowIfNullOrWhiteSpace(blobName);

        BlobClient blob = _serviceClient
            .GetBlobContainerClient(containerName)
            .GetBlobClient(blobName);

        try
        {
            Response<bool> response = await blob.DeleteIfExistsAsync(cancellationToken: ct).ConfigureAwait(false);
            return response.Value;
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return false;
        }
    }

    private async Task<T?> DownloadJsonAsync<T>(string containerName, string blobName, CancellationToken ct)
        where T : class
    {
        BlobClient blob = _serviceClient
            .GetBlobContainerClient(containerName)
            .GetBlobClient(blobName);

        try
        {
            Response<BlobDownloadResult> response = await blob.DownloadContentAsync(ct).ConfigureAwait(false);
            return JsonSerializer.Deserialize<T>(response.Value.Content.ToMemory().Span, BankPuzzle.JsonOptions);
        }
        catch (RequestFailedException ex) when (ex.Status == 404)
        {
            return null;
        }
    }
}
