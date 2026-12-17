using System.Globalization;
using System.Text.Json.Serialization;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Core.Daily;

public static class DailyArchivePaths
{
    public const string ContainerName = "daily-archive";

    public static string GetBlobName(DateOnly date) =>
        $"{date.ToString("yyyy", CultureInfo.InvariantCulture)}/{date.ToString("MM", CultureInfo.InvariantCulture)}/{date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.json";

    public static string GetBlobArchivePath(DateOnly date) =>
        $"{ContainerName}/{GetBlobName(date)}";
}

public sealed record DailyArchiveEntry
{
    public const int CurrentSchemaVersion = 1;

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    public Guid DailyPuzzleId { get; init; }

    public required string Date { get; init; }

    public required string Difficulty { get; init; }

    public int ClueCount { get; init; }

    public required string Clues { get; init; }

    public required string Solution { get; init; }

    [JsonConverter(typeof(UtcDateTimeJsonConverter))]
    public DateTime CreatedAtUtc { get; init; }
}
