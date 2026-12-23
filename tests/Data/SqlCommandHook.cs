using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerSudoku.Tests.Data;

// Runs a callback with the SQL text before each command is sent.
internal sealed class SqlCommandHook(Func<string, Task> beforeCommand) : DbCommandInterceptor
{
    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await beforeCommand(command.CommandText);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await beforeCommand(command.CommandText);
        return result;
    }
}
