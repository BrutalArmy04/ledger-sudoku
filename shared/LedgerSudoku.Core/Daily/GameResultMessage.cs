using System.Text.Json;
using System.Text.Json.Serialization;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Core.Daily;

public sealed record GameResultMessage
{
    public const int CurrentSchemaVersion = 1;

    public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    public int SchemaVersion { get; init; }

    public Guid GameId { get; init; }

    public string UserOid { get; init; } = string.Empty;

    public string DisplayName { get; init; } = string.Empty;

    public Guid DailyPuzzleId { get; init; }

    public string PuzzleDate { get; init; } = string.Empty;

    public string SubmittedGrid { get; init; } = string.Empty;

    [JsonConverter(typeof(UtcDateTimeJsonConverter))]
    public DateTime StartedAtUtc { get; init; }

    [JsonConverter(typeof(UtcDateTimeJsonConverter))]
    public DateTime SubmittedAtUtc { get; init; }

    public int ServerElapsedSeconds { get; init; }

    public int ClientSeconds { get; init; }

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }
}
