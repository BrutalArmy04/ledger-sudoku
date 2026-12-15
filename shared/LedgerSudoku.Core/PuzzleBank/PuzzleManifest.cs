using System.Text.Json.Serialization;
using LedgerSudoku.Core.Engine;

namespace LedgerSudoku.Core.PuzzleBank;

public sealed record PuzzleManifest
{
    public const int CurrentSchemaVersion = 1;

    private IReadOnlyList<string> _blobs = [];
    private IReadOnlyList<string> _retired = [];

    public int SchemaVersion { get; init; } = CurrentSchemaVersion;

    [JsonConverter(typeof(DifficultyJsonConverter))]
    public Difficulty Difficulty { get; init; }

    [JsonConverter(typeof(UtcDateTimeJsonConverter))]
    public DateTime UpdatedAtUtc { get; init; }

    public IReadOnlyList<string> Blobs
    {
        get => _blobs;
        init => _blobs = value ?? [];
    }

    public IReadOnlyList<string> Retired
    {
        get => _retired;
        init => _retired = value ?? [];
    }
}
