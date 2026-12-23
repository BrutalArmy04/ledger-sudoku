using System.Data.Common;
using System.Reflection;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace LedgerSudoku.Tests.Data;

internal static class SqlFaults
{
    public const int DatabaseUnavailable = 40613;

    // SqlException has no public constructor, so tests must build it through reflection.
    public static SqlException Create(int number)
    {
        const BindingFlags Instance = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;

        ConstructorInfo errorConstructor = typeof(SqlError)
            .GetConstructors(Instance)
            .Where(c => c.GetParameters().FirstOrDefault()?.ParameterType == typeof(int))
            .OrderBy(c => c.GetParameters().Length)
            .First();
        object error = errorConstructor.Invoke(BuildArguments(errorConstructor, number));

        var errors = (SqlErrorCollection)Activator.CreateInstance(typeof(SqlErrorCollection), nonPublic: true)!;
        typeof(SqlErrorCollection).GetMethod("Add", Instance)!.Invoke(errors, [error]);

        MethodInfo factory = typeof(SqlException)
            .GetMethods(BindingFlags.Static | BindingFlags.NonPublic)
            .Where(m => m.Name == "CreateException"
                && m.GetParameters().FirstOrDefault()?.ParameterType == typeof(SqlErrorCollection))
            .OrderBy(m => m.GetParameters().Length)
            .First();
        return (SqlException)factory.Invoke(null, BuildArguments(factory, errors))!;
    }

    private static object?[] BuildArguments(MethodBase method, object first) =>
        method.GetParameters()
            .Select((parameter, index) =>
                index == 0 ? first
                : parameter.ParameterType == typeof(string) ? "test"
                : parameter.ParameterType.IsValueType ? Activator.CreateInstance(parameter.ParameterType)
                : null)
            .ToArray();
}

internal sealed class FailingConnectionInterceptor(int failures) : DbConnectionInterceptor
{
    private int _attempts;

    public int Attempts => _attempts;

    public override ValueTask<InterceptionResult> ConnectionOpeningAsync(
        DbConnection connection,
        ConnectionEventData eventData,
        InterceptionResult result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Increment(ref _attempts) <= failures)
        {
            throw SqlFaults.Create(SqlFaults.DatabaseUnavailable);
        }

        return ValueTask.FromResult(result);
    }
}

internal sealed class LostReplyInterceptor(string commandFragment) : DbCommandInterceptor
{
    private int _lostReplies;

    public bool ReplyWasLost => _lostReplies > 0;

    // Fails after SQL Server has executed the first matching command.
    public override async ValueTask<DbDataReader> ReaderExecutedAsync(
        DbCommand command,
        CommandExecutedEventData eventData,
        DbDataReader result,
        CancellationToken cancellationToken = default)
    {
        if (command.CommandText.Contains(commandFragment, StringComparison.Ordinal)
            && Interlocked.CompareExchange(ref _lostReplies, 1, 0) == 0)
        {
            await result.DisposeAsync();
            throw SqlFaults.Create(SqlFaults.DatabaseUnavailable);
        }

        return result;
    }
}
