using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Core.Data;

public static class SqlExceptionHelper
{
    private const int UniqueIndexViolation = 2601;
    private const int UniqueConstraintViolation = 2627;

    public static bool IsUniqueViolation(DbUpdateException ex) =>
        ex.InnerException is SqlException { Number: UniqueConstraintViolation or UniqueIndexViolation };

    public static bool IsUniqueViolation<TEntity>(DbUpdateException ex, string constraintName)
        where TEntity : class
    {
        if (ex.InnerException is not SqlException sqlEx)
        {
            return false;
        }

        if (sqlEx.Number is not (UniqueConstraintViolation or UniqueIndexViolation))
        {
            return false;
        }

        if (!ex.Entries.Any(entry => entry.Entity is TEntity))
        {
            return false;
        }

        // SqlException exposes no dedicated constraint-name property, so we match the
        // quoted constraint identifier (which SQL Server emits regardless of server language).
        return sqlEx.Message.Contains($"'{constraintName}'", StringComparison.OrdinalIgnoreCase);
    }
}
