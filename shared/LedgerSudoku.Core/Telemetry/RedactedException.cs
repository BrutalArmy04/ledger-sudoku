using System.Text;
using Microsoft.Data.SqlClient;

namespace LedgerSudoku.Core.Telemetry;

// Keeps the types, SQL error numbers and stack trace of an exception, but none of its messages.
// Messages can hold personal data: SQL Server puts the duplicate key, such as a user id, in the text.
public sealed class RedactedException : Exception
{
    private const int MaxDepth = 8;
    private readonly string? _stackTrace;

    private RedactedException(string message, string? stackTrace)
        : base(message)
    {
        _stackTrace = stackTrace;
    }

    public override string? StackTrace => _stackTrace ?? base.StackTrace;

    public static RedactedException From(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception as RedactedException ?? new RedactedException(Describe(exception), exception.StackTrace);
    }

    public override string ToString() =>
        StackTrace is { } stackTrace ? $"{Message}{Environment.NewLine}{stackTrace}" : Message;

    private static string Describe(Exception exception)
    {
        var text = new StringBuilder();
        Exception? current = exception;
        for (int depth = 0; current is not null && depth < MaxDepth; depth++, current = current.InnerException)
        {
            if (depth > 0)
            {
                text.Append(" > ");
            }

            text.Append(current.GetType().FullName);
            if (current is SqlException sql)
            {
                text.Append(" (SQL error ").Append(sql.Number).Append(')');
            }
        }

        return text.ToString();
    }
}
