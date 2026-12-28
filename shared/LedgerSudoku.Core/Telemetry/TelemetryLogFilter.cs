using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LedgerSudoku.Core.Telemetry;

public static class TelemetryLogFilter
{
    private const string OwnCategoryPrefix = "LedgerSudoku.";
    private const string HostLifetimeCategory = "Microsoft.Hosting.Lifetime";
    private const string ExportedProvider = "OpenTelemetry.Logs.OpenTelemetryLoggerProvider";

    public static bool IsOwnCategory(string? category) =>
        category?.StartsWith(OwnCategoryPrefix, StringComparison.Ordinal) == true;

    // Other log providers do not pass through the redaction, and Azure collects their output too.
    // They get only this project's own lines and the start and stop messages.
    public static void Apply(IServiceCollection services, params string[] otherProviders)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.Configure<LoggerFilterOptions>(options =>
        {
            options.Rules.Add(new LoggerFilterRule(ExportedProvider, null, null, (_, category, level) =>
                level >= (IsOwnCategory(category) ? LogLevel.Information : LogLevel.Warning)));

            foreach (string provider in otherProviders)
            {
                options.Rules.Add(new LoggerFilterRule(provider, null, null, (_, category, level) =>
                    level >= LogLevel.Information && (IsOwnCategory(category) || category == HostLifetimeCategory)));
            }
        });
    }
}
