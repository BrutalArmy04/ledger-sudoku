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
        string? connectionString = Environment.GetEnvironmentVariable(ConnectionStringVariable);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            connectionString = LocalDbConnectionString;
        }

        var builder = new DbContextOptionsBuilder<AppDbContext>();
        builder.UseLedgerSqlServer(connectionString);

        return new AppDbContext(builder.Options);
    }
}
