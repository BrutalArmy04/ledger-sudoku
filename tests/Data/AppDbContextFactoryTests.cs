using LedgerSudoku.Core.Data;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace LedgerSudoku.Tests.Data;

// The variable is process-wide and API test hosts read it too, so these tests never run in parallel with others.
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class EnvironmentVariableCollection
{
    public const string Name = "EnvironmentVariable";
}

[Collection(EnvironmentVariableCollection.Name)]
public sealed class AppDbContextFactoryTests
{
    [Fact]
    public void CreateDbContext_VariableSet_UsesItWithRetry()
    {
        using AppDbContext db = CreateWithVariable("Server=configured.example;Database=ConfiguredDb;Encrypt=True");

        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        Assert.Equal("configured.example", connection.DataSource);
        Assert.Equal("ConfiguredDb", connection.InitialCatalog);
        Assert.True(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void CreateDbContext_VariableMissingOrBlank_UsesLocalDb(string? value)
    {
        using AppDbContext db = CreateWithVariable(value);

        var connection = new SqlConnectionStringBuilder(db.Database.GetConnectionString());
        Assert.Equal("(localdb)\\MSSQLLocalDB", connection.DataSource);
        Assert.Equal("LedgerSudokuDev", connection.InitialCatalog);
        Assert.True(connection.IntegratedSecurity);
        Assert.Empty(connection.Password);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void ResolveConnectionString_MissingOutsideWindows_ThrowsInsteadOfUsingLocalDb(string? value)
    {
        var error = Assert.Throws<InvalidOperationException>(
            () => AppDbContextFactory.ResolveConnectionString(value, isWindows: false));

        Assert.Contains($"{AppDbContextFactory.ConnectionStringVariable} is not set", error.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("(localdb)", error.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ResolveConnectionString_Configured_IsUsedOnEveryPlatform(bool isWindows)
    {
        const string configured = "Server=configured.example;Database=ConfiguredDb";

        Assert.Equal(configured, AppDbContextFactory.ResolveConnectionString(configured, isWindows));
    }

    private static AppDbContext CreateWithVariable(string? value)
    {
        string? original = Environment.GetEnvironmentVariable(AppDbContextFactory.ConnectionStringVariable);
        try
        {
            Environment.SetEnvironmentVariable(AppDbContextFactory.ConnectionStringVariable, value);
            return new AppDbContextFactory().CreateDbContext([]);
        }
        finally
        {
            Environment.SetEnvironmentVariable(AppDbContextFactory.ConnectionStringVariable, original);
        }
    }
}
