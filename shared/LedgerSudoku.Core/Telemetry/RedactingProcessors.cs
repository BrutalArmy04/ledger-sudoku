using System.Diagnostics;
using OpenTelemetry;
using OpenTelemetry.Logs;

namespace LedgerSudoku.Core.Telemetry;

// Exports the full text only for this project's own log lines. Libraries put values in theirs,
// so for them only the category, the event name and the redacted exception are kept.
public sealed class RedactingLogProcessor : BaseProcessor<LogRecord>
{
    public const string StackTraceAttribute = "stackTrace";
    private const int MaxStackTraceLength = 8000;

    public override void OnEnd(LogRecord data)
    {
        ArgumentNullException.ThrowIfNull(data);

        if (!TelemetryLogFilter.IsOwnCategory(data.CategoryName))
        {
            string text = $"{data.CategoryName}: {data.EventId.Name ?? data.EventId.Id.ToString()}";
            data.Attributes = [];
            data.Body = text;
            data.FormattedMessage = text;
        }

        if (data.Exception is not null)
        {
            RedactedException redacted = RedactedException.From(data.Exception);
            data.Exception = redacted;

            // The exporter reads stack frames only from exceptions that were thrown, and this one was not.
            if (redacted.StackTrace is { Length: > 0 } stackTrace)
            {
                string text = stackTrace.Length > MaxStackTraceLength ? stackTrace[..MaxStackTraceLength] : stackTrace;
                data.Attributes = [.. data.Attributes ?? [], new(StackTraceAttribute, text)];
            }
        }
    }
}

public sealed class RedactingActivityProcessor : BaseProcessor<Activity>
{
    private static readonly string[] AddressTags = ["url.full", "url.path", "http.url", "http.target"];
    private static readonly string[] RemovedTags = ["url.query", "client.address", "http.client_ip"];
    private static readonly string[] RemovedPrefixes =
        ["db.query.parameter.", "http.request.header.", "http.response.header.", "enduser.", "exception."];

    public override void OnEnd(Activity data)
    {
        ArgumentNullException.ThrowIfNull(data);

        // Libraries copy the exception message here.
        if (data.StatusDescription is not null)
        {
            data.SetStatus(data.Status);
        }

        foreach ((string key, object? value) in data.TagObjects.ToList())
        {
            if (RemovedTags.Contains(key) || RemovedPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.Ordinal)))
            {
                data.SetTag(key, null);
            }
            else if (AddressTags.Contains(key) && value?.ToString() is { } address && address.Contains('?'))
            {
                data.SetTag(key, address[..address.IndexOf('?')]);
            }
        }
    }
}
