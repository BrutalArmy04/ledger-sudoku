using Microsoft.Extensions.Configuration;

namespace LedgerSudoku.Core.Telemetry;

public sealed record TelemetrySettings(string ConnectionString, string ClientId)
{
    public const string ConnectionStringKey = "APPLICATIONINSIGHTS_CONNECTION_STRING";
    public const string ClientIdKey = "AZURE_CLIENT_ID";

    // Null when telemetry is off, which is the default everywhere outside Azure.
    public static TelemetrySettings? Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? connectionString = configuration[ConnectionStringKey];
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        if (!Guid.TryParseExact(configuration[ClientIdKey]?.Trim(), "D", out Guid clientId) || clientId == Guid.Empty)
        {
            throw new InvalidOperationException(
                $"'{ConnectionStringKey}' is set, so '{ClientIdKey}' must be the client id (a GUID) of the managed identity that sends telemetry. "
                + $"To run without telemetry, remove '{ConnectionStringKey}'.");
        }

        return new TelemetrySettings(connectionString.Trim(), clientId.ToString("D"));
    }
}
