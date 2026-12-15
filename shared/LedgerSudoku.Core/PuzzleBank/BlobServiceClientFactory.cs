using Azure.Identity;
using Azure.Storage.Blobs;
using Microsoft.Extensions.Configuration;

namespace LedgerSudoku.Core.PuzzleBank;

public static class BlobServiceClientFactory
{
    public const string ServiceUriKey = "BlobStorage:ServiceUri";
    public const string ConnectionStringKey = "BlobStorage:ConnectionString";

    public static BlobServiceClient Create(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        return Create(configuration[ServiceUriKey], configuration[ConnectionStringKey]);
    }

    public static BlobServiceClient Create(string? serviceUri, string? connectionString)
    {
        bool hasUri = !string.IsNullOrWhiteSpace(serviceUri);
        bool hasConnectionString = !string.IsNullOrWhiteSpace(connectionString);

        if (hasUri == hasConnectionString)
        {
            string message = hasUri
                ? $"Both '{ServiceUriKey}' and '{ConnectionStringKey}' are configured; set exactly one."
                : $"Neither '{ServiceUriKey}' nor '{ConnectionStringKey}' is configured; set exactly one.";
            throw new InvalidOperationException(message);
        }

        if (hasUri)
        {
            string trimmedUri = serviceUri!.Trim();
            if (!Uri.TryCreate(trimmedUri, UriKind.Absolute, out Uri? uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp))
            {
                throw new InvalidOperationException(
                    $"'{ServiceUriKey}' must be an absolute http or https URI (got '{serviceUri}').");
            }

            return new BlobServiceClient(uri, new DefaultAzureCredential());
        }

        return new BlobServiceClient(connectionString!.Trim());
    }
}
