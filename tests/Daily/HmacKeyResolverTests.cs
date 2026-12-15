using LedgerSudoku.Api.Daily;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

public sealed class HmacKeyResolverTests
{
    [Theory]
    [InlineData("Development")]
    [InlineData("Production")]
    public void Resolve_ValidBase64Key_ReturnsDecodedBytesAndNotEphemeral(string envName)
    {
        byte[] expected = Enumerable.Range(10, 32).Select(i => (byte)i).ToArray();
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [HmacKeyResolver.SigningKeyConfigKey] = Convert.ToBase64String(expected)
        });

        var (key, isEphemeral) = HmacKeyResolver.Resolve(config, new StubHostEnvironment(envName));

        Assert.False(isEphemeral);
        Assert.Equal(expected, key);
    }

    [Fact]
    public void Resolve_KeyTooShort_ThrowsInvalidOperationExceptionNamingKey()
    {
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [HmacKeyResolver.SigningKeyConfigKey] = Convert.ToBase64String(new byte[31])
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            HmacKeyResolver.Resolve(config, new StubHostEnvironment(Environments.Development)));

        Assert.Contains(HmacKeyResolver.SigningKeyConfigKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_InvalidBase64_ThrowsInvalidOperationExceptionNamingKey()
    {
        IConfiguration config = BuildConfig(new Dictionary<string, string?>
        {
            [HmacKeyResolver.SigningKeyConfigKey] = "not-valid-base64!!!"
        });

        var ex = Assert.Throws<InvalidOperationException>(() =>
            HmacKeyResolver.Resolve(config, new StubHostEnvironment(Environments.Development)));

        Assert.Contains(HmacKeyResolver.SigningKeyConfigKey, ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Resolve_MissingInDevelopment_ReturnsEphemeral32ByteRandomKey()
    {
        IConfiguration config = BuildConfig([]);
        var env = new StubHostEnvironment(Environments.Development);

        var (key1, isEphemeral1) = HmacKeyResolver.Resolve(config, env);
        var (key2, isEphemeral2) = HmacKeyResolver.Resolve(config, env);

        Assert.True(isEphemeral1);
        Assert.True(isEphemeral2);
        Assert.Equal(32, key1.Length);
        Assert.Equal(32, key2.Length);
        Assert.NotEqual(key1, key2);
    }

    [Fact]
    public void Resolve_MissingInProduction_ThrowsInvalidOperationExceptionNamingKey()
    {
        IConfiguration config = BuildConfig([]);

        var ex = Assert.Throws<InvalidOperationException>(() =>
            HmacKeyResolver.Resolve(config, new StubHostEnvironment(Environments.Production)));

        Assert.Contains(HmacKeyResolver.SigningKeyConfigKey, ex.Message, StringComparison.Ordinal);
    }

    private static IConfiguration BuildConfig(Dictionary<string, string?> values) =>
        new ConfigurationBuilder().AddInMemoryCollection(values).Build();

    private sealed class StubHostEnvironment(string environmentName) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = environmentName;
        public string ApplicationName { get; set; } = "LedgerSudoku.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
