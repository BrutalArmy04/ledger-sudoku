using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry;
using OpenTelemetry.Logs;
using OpenTelemetry.Trace;

namespace LedgerSudoku.Core.Telemetry;

public static class TelemetryRedaction
{
    // Call this before adding an exporter: processors run in the order in which they are added.
    public static IOpenTelemetryBuilder AddLedgerRedaction(this IOpenTelemetryBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.PostConfigure<OpenTelemetryLoggerOptions>(options => options.IncludeScopes = false);
        return builder
            .WithTracing(tracing => tracing.AddProcessor(new RedactingActivityProcessor()))
            .WithLogging(logging => logging.AddProcessor(new RedactingLogProcessor()));
    }
}
