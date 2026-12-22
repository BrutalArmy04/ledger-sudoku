using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerSudoku.Tests.Data;

internal sealed class SqlCommandCounter : DbCommandInterceptor
{
    private int _count;
    private int _failuresLeft;
    private TaskCompletionSource? _gate;
    private readonly TaskCompletionSource _firstCommand = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public int Count => Volatile.Read(ref _count);

    public Task FirstCommandStarted => _firstCommand.Task;

    public void Block() => _gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

    public void Release() => _gate?.TrySetResult();

    public void FailNext() => _failuresLeft = 1;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await OnCommandAsync(cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await OnCommandAsync(cancellationToken);
        return result;
    }

    private async Task OnCommandAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _count);
        _firstCommand.TrySetResult();

        if (Interlocked.Decrement(ref _failuresLeft) == 0)
        {
            throw new InvalidOperationException("Injected SQL failure.");
        }

        if (_gate is { } gate)
        {
            await gate.Task.WaitAsync(cancellationToken);
        }
    }
}
