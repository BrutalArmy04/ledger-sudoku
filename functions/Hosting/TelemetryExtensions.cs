using Azure.Identity;
using Azure.Monitor.OpenTelemetry.Exporter;
using LedgerSudoku.Core.Telemetry;
using Microsoft.Azure.Functions.Worker;
using Microsoft.Azure.Functions.Worker.Builder;
using Microsoft.Azure.Functions.Worker.OpenTelemetry;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using OpenTelemetry;
using OpenTelemetry.Trace;

namespace LedgerSudoku.Functions.Hosting;

public static class TelemetryExtensions
{
    // The host receives these logs. The type is internal, so only its name can be used.
    private const string HostLogProvider = "Microsoft.Azure.Functions.Worker.Logging.WorkerLoggerProvider";
    private const string ConsoleLogProvider = "Microsoft.Extensions.Logging.Console.ConsoleLoggerProvider";

    // Does nothing unless an Application Insights connection string is configured.
    public static void AddLedgerTelemetry(this FunctionsApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        TelemetrySettings? settings = TelemetrySettings.Read(builder.Configuration);
        if (settings is null)
        {
            return;
        }

        builder.UseMiddleware((_, next) => RedactFailureAsync(next));
        TelemetryLogFilter.Apply(builder.Services, HostLogProvider, ConsoleLogProvider);

        builder.Services.AddOpenTelemetry()
            .UseFunctionsWorkerDefaults()
            .AddLedgerRedaction()
            .WithTracing(tracing => tracing.AddSource("Azure.*").AddSqlClientInstrumentation())
            .UseAzureMonitorExporter(options =>
            {
                options.ConnectionString = settings.ConnectionString;
                options.Credential = new ManagedIdentityCredential(
                    ManagedIdentityId.FromUserAssignedClientId(settings.ClientId));
                options.EnableLiveMetrics = false;

                // This filter compares the trace flags exactly. .NET 10 also sets the random id flag, so it
                // would drop every log written during a request.
                options.EnableTraceBasedLogsSampler = false;
            });
    }

    // The Functions host logs the message of a failed function by itself, so the text must be safe
    // before it leaves the worker. The function still fails and is retried as before.
    public static async Task RedactFailureAsync(Func<Task> next)
    {
        ArgumentNullException.ThrowIfNull(next);

        try
        {
            await next().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw RedactedException.From(ex);
        }
    }
}
