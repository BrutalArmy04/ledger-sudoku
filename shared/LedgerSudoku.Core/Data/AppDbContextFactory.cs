using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace LedgerSudoku.Core.Data;

// Used only by dotnet-ef and migration bundles, so they do not start the API host.
public sealed class AppDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public const string ConnectionStringVariable = "ConnectionStrings__DefaultConnection";

    private const string LocalDbConnectionString =
        "Server=(localdb)\\MSSQLLocalDB;Database=LedgerSudokuDev;Trusted_Connection=True;Encrypt=False";

    public AppDbContext CreateDbContext(string[] args)
    {
        string connectionString = ResolveConnectionString(
            Environment.GetEnvironmentVariable(ConnectionStringVariable),
            OperatingSystem.IsWindows());

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.UseLedgerSqlServer(connectionString);

        return new AppDbContext(builder.Options);
    }

    // LocalDB exists only on Windows. Elsewhere, such as in the migration image, a missing value is an error.
    public static string ResolveConnectionString(string? configured, bool isWindows)
    {
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return configured;
        }

        return isWindows
            ? LocalDbConnectionString
            : throw new InvalidOperationException(
                $"{ConnectionStringVariable} is not set. Set this environment variable to the SQL Server connection string.");
    }
}
