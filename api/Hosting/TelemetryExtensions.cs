using Azure.Identity;
using Azure.Monitor.OpenTelemetry.AspNetCore;
using LedgerSudoku.Core.Telemetry;
using Microsoft.Extensions.Logging.Console;
using OpenTelemetry.Instrumentation.AspNetCore;
using OpenTelemetry.Trace;

namespace LedgerSudoku.Api.Hosting;

public static class TelemetryExtensions
{
    // Does nothing unless an Application Insights connection string is configured.
    public static void AddLedgerTelemetry(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        TelemetrySettings? settings = TelemetrySettings.Read(builder.Configuration);
        if (settings is null)
        {
            return;
        }

        TelemetryLogFilter.Apply(builder.Services, typeof(ConsoleLoggerProvider).FullName!);

        var telemetry = builder.Services.AddOpenTelemetry();
        telemetry.AddLedgerRedaction();
        telemetry.UseAzureMonitor(options =>
        {
            options.ConnectionString = settings.ConnectionString;
            options.Credential = new ManagedIdentityCredential(
                ManagedIdentityId.FromUserAssignedClientId(settings.ClientId));
            options.EnableLiveMetrics = false;

            // This filter compares the trace flags exactly. .NET 10 also sets the random id flag, so it
            // would drop every log written during a request.
            options.EnableTraceBasedLogsSampler = false;
        });

        // The distro adds its own copy only when this package is absent, so register it explicitly.
        telemetry.WithTracing(tracing => tracing.AddSqlClientInstrumentation());

        // Probes call this address every few seconds.
        builder.Services.Configure<AspNetCoreTraceInstrumentationOptions>(options =>
            options.Filter = context => !context.Request.Path.StartsWithSegments("/api/health"));
    }
}
