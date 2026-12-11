using LedgerSudoku.Core.Data;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace LedgerSudoku.Tests.Fixtures;

[CollectionDefinition(Name)]
public sealed class LocalDbCollection : ICollectionFixture<LocalDbFixture>
{
    public const string Name = "LocalDb";
}

public sealed class LocalDbFixture : IAsyncLifetime
{
    public const string DefaultTestConnectionString =
        "Server=(localdb)\\MSSQLLocalDB;Database=LedgerSudokuTest;Trusted_Connection=True;Encrypt=False";

    public string ConnectionString { get; }

    public WebApplicationFactory<Program> Factory { get; private set; } = null!;

    public LocalDbFixture() : this(DefaultTestConnectionString)
    {
    }

    internal LocalDbFixture(string connectionString)
    {
        EnsureTestDatabaseName(connectionString);
        ConnectionString = connectionString;
    }

    public static void EnsureTestDatabaseName(string connectionString)
    {
        var builder = new SqlConnectionStringBuilder(connectionString);
        var dbName = builder.InitialCatalog;

        if (string.IsNullOrWhiteSpace(dbName) || !dbName.EndsWith("Test", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Refusing to run test database operations against '{dbName}'. Database name must end with 'Test'.");
        }
    }

    public async Task InitializeAsync()
    {
        EnsureTestDatabaseName(ConnectionString);

        await using (var db = CreateDbContext())
        {
            await db.Database.EnsureDeletedAsync();
            await db.Database.MigrateAsync();
        }

        Factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseSetting("ConnectionStrings:DefaultConnection", ConnectionString);
            });

        using var scope = Factory.Services.CreateScope();
        var appDb = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        var actualDbName = appDb.Database.GetDbConnection().Database;
        if (string.IsNullOrWhiteSpace(actualDbName) || !actualDbName.EndsWith("Test", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"WebApplicationFactory resolved non-test database '{actualDbName}'.");
        }
    }

    public async Task DisposeAsync()
    {
        if (Factory is not null)
        {
            await Factory.DisposeAsync();
        }

        EnsureTestDatabaseName(ConnectionString);
        await using var db = CreateDbContext();
        await db.Database.EnsureDeletedAsync();
    }

    public AppDbContext CreateDbContext()
    {
        var options = new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlServer(ConnectionString, sql =>
                sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName))
            .Options;

        return new AppDbContext(options);
    }

    public HttpClient CreateAuthenticatedClient(string oid, string displayName)
    {
        var client = Factory.CreateClient();
        client.DefaultRequestHeaders.Authorization =
            new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", $"dev:{oid}:{displayName}");
        return client;
    }
}
