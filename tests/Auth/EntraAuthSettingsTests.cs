using LedgerSudoku.Api.Auth;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace LedgerSudoku.Tests.Auth;

public sealed class EntraAuthSettingsTests
{
    [Fact]
    public void Read_CompleteSettings_AreAccepted()
    {
        EntraAuthSettings settings = Read();

        Assert.Equal(FakeEntraTenant.Authority, settings.Authority);
        Assert.Equal(FakeEntraTenant.TenantId, settings.TenantId);
        Assert.Equal(FakeEntraTenant.ApiClientId, settings.Audience);
        Assert.Equal(FakeEntraTenant.Scope, settings.RequiredScope);
        Assert.False(settings.UseTokenName);
    }

    [Theory]
    [InlineData("true", true)]
    [InlineData("True", true)]
    [InlineData("false", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Read_UseTokenName_IsOffUnlessTurnedOn(string? value, bool expected) =>
        Assert.Equal(expected, Read((EntraAuthSettings.UseTokenNameKey, value)).UseTokenName);

    [Theory]
    [InlineData(EntraAuthSettings.AuthorityKey, "http://contoso.ciamlogin.com/t/v2.0")]
    [InlineData(EntraAuthSettings.AuthorityKey, "contoso.ciamlogin.com/t/v2.0")]
    [InlineData(EntraAuthSettings.AuthorityKey, "https://contoso.ciamlogin.com/t")]
    [InlineData(EntraAuthSettings.AuthorityKey, "https://contoso.ciamlogin.com/t/v2.0/")]
    [InlineData(EntraAuthSettings.AuthorityKey, "https://contoso.ciamlogin.com/t?p=/v2.0")]
    [InlineData(EntraAuthSettings.AuthorityKey, "https://contoso.ciamlogin.com/t#/v2.0")]
    [InlineData(EntraAuthSettings.AuthorityKey, "https://user@contoso.ciamlogin.com/t/v2.0")]
    [InlineData(EntraAuthSettings.AuthorityKey, " https://contoso.ciamlogin.com/t/v2.0")]
    [InlineData(EntraAuthSettings.TenantIdKey, "contoso.onmicrosoft.com")]
    [InlineData(EntraAuthSettings.TenantIdKey, "00000000-0000-0000-0000-000000000000")]
    [InlineData(EntraAuthSettings.AudienceKey, "api://22222222-2222-4222-8222-222222222222")]
    [InlineData(EntraAuthSettings.AudienceKey, "00000000-0000-0000-0000-000000000000")]
    [InlineData(EntraAuthSettings.RequiredScopeKey, "games.access openid")]
    [InlineData(EntraAuthSettings.RequiredScopeKey, "api://22222222-2222-4222-8222-222222222222/games.access")]
    [InlineData(EntraAuthSettings.UseTokenNameKey, "yes")]
    [InlineData(EntraAuthSettings.UseTokenNameKey, "1")]
    public void Read_MalformedSetting_IsNamed(string key, string value)
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Read((key, value)));

        Assert.Contains($"'{key}' must be", ex.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    public void Read_MissingSettings_AreAllNamedAtOnce(string? value)
    {
        string[] keys =
        [
            EntraAuthSettings.AuthorityKey,
            EntraAuthSettings.TenantIdKey,
            EntraAuthSettings.AudienceKey,
            EntraAuthSettings.RequiredScopeKey
        ];

        var ex = Assert.Throws<InvalidOperationException>(() => Read([.. keys.Select(key => (key, value))]));

        Assert.All(keys, key => Assert.Contains($"'{key}' is missing", ex.Message));
    }

    [Theory]
    [InlineData(EntraAuthSettings.AuthorityKey)]
    [InlineData(EntraAuthSettings.TenantIdKey)]
    [InlineData(EntraAuthSettings.AudienceKey)]
    [InlineData(EntraAuthSettings.RequiredScopeKey)]
    public void ApiStartup_WithOneSettingMissing_FailsFast(string missingKey)
    {
        using var factory = new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            foreach ((string key, string? value) in FakeEntraTenant.Settings().Where(s => s.Key != missingKey))
            {
                builder.UseSetting(key, value);
            }
        });

        var ex = Assert.Throws<InvalidOperationException>(() => factory.CreateClient());
        Assert.Contains($"'{missingKey}' is missing", ex.Message);
    }

    private static EntraAuthSettings Read(params (string Key, string? Value)[] changes)
    {
        Dictionary<string, string?> values = FakeEntraTenant.Settings();
        foreach ((string key, string? value) in changes)
        {
            values[key] = value;
        }

        return EntraAuthSettings.Read(new ConfigurationBuilder().AddInMemoryCollection(values).Build());
    }
}
