using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Core.Data;

public static class AppDbContextOptionsExtensions
{
    // Sized for an Azure SQL serverless resume of about one minute (error 40613).
    // EF Core adds 5 s to each delay for that error, so the waits total about 71 s.
    public const int MaxRetryCount = 6;
    public static readonly TimeSpan MaxRetryDelay = TimeSpan.FromSeconds(15);

    public static DbContextOptionsBuilder UseLedgerSqlServer(
        this DbContextOptionsBuilder options,
        string connectionString)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        return options.UseSqlServer(connectionString, sql =>
            sql.MigrationsAssembly(typeof(AppDbContext).Assembly.FullName)
                .EnableRetryOnFailure(MaxRetryCount, MaxRetryDelay, errorNumbersToAdd: null));
    }
}
