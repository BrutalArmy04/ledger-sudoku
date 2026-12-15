using Azure.Storage.Blobs;
using LedgerSudoku.Core.PuzzleBank;
using Microsoft.Extensions.Configuration;
using Xunit;

namespace LedgerSudoku.Tests.PuzzleBank;

public sealed class BlobServiceClientFactoryTests
{
    [Fact]
    public void Create_WithOnlyServiceUri_ReturnsClientWithoutNetworkCall()
    {
        const string expectedUri = "https://ledgersudokudev.blob.core.windows.net/";
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [BlobServiceClientFactory.ServiceUriKey] = expectedUri
        });

        BlobServiceClient client = BlobServiceClientFactory.Create(config);

        Assert.Equal(new Uri(expectedUri), client.Uri);
    }

    [Fact]
    public void Create_WithOnlyConnectionString_ReturnsClientWithoutNetworkCall()
    {
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [BlobServiceClientFactory.ConnectionStringKey] = "UseDevelopmentStorage=true"
        });

        BlobServiceClient client = BlobServiceClientFactory.Create(config);

        Assert.Equal("devstoreaccount1", client.AccountName);
        Assert.Contains("127.0.0.1:10000", client.Uri.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithBothConfigured_ThrowsInvalidOperationExceptionNamingBothKeys()
    {
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [BlobServiceClientFactory.ServiceUriKey] = "https://ledgersudokudev.blob.core.windows.net",
            [BlobServiceClientFactory.ConnectionStringKey] = "UseDevelopmentStorage=true"
        });

        var ex = Assert.Throws<InvalidOperationException>(() => BlobServiceClientFactory.Create(config));
        Assert.Contains(BlobServiceClientFactory.ServiceUriKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(BlobServiceClientFactory.ConnectionStringKey, ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    [InlineData("   ", "   ")]
    public void Create_WithNeitherConfigured_ThrowsInvalidOperationExceptionNamingBothKeys(
        string? serviceUri,
        string? connectionString)
    {
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [BlobServiceClientFactory.ServiceUriKey] = serviceUri,
            [BlobServiceClientFactory.ConnectionStringKey] = connectionString
        });

        var ex = Assert.Throws<InvalidOperationException>(() => BlobServiceClientFactory.Create(config));
        Assert.Contains(BlobServiceClientFactory.ServiceUriKey, ex.Message, StringComparison.Ordinal);
        Assert.Contains(BlobServiceClientFactory.ConnectionStringKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Create_WithInvalidServiceUri_ThrowsInvalidOperationException()
    {
        var ex = Assert.Throws<InvalidOperationException>(() =>
            BlobServiceClientFactory.Create("not-a-valid-uri", null));

        Assert.Contains(BlobServiceClientFactory.ServiceUriKey, ex.Message, StringComparison.Ordinal);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder()
            .AddInMemoryCollection(values)
            .Build();
}
