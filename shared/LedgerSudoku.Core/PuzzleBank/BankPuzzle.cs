using System.Text.Json;
using System.Text.Json.Serialization;
using LedgerSudoku.Core.Engine;

namespace LedgerSudoku.Core.PuzzleBank;

public sealed record BankPuzzle(
    Guid PuzzleId,
    [property: JsonConverter(typeof(DifficultyJsonConverter))] Difficulty Difficulty,
    int ClueCount,
    string Clues,
    string Solution,
    [property: JsonConverter(typeof(UtcDateTimeJsonConverter))] DateTime GeneratedAtUtc,
    long GenerationMs)
{
    public static readonly JsonSerializerOptions JsonOptions = CreateJsonOptions();

    private static JsonSerializerOptions CreateJsonOptions()
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = false
        };
        options.Converters.Add(new DifficultyJsonConverter());
        options.Converters.Add(new UtcDateTimeJsonConverter());
        return options;
    }
}

public sealed class DifficultyJsonConverter : JsonConverter<Difficulty>
{
    public override Difficulty Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected difficulty name string.");
        }

        string? value = reader.GetString();
        if (value is null)
        {
            throw new JsonException("Difficulty cannot be null.");
        }

        try
        {
            return DifficultyExtensions.ParseDifficulty(value);
        }
        catch (ArgumentException ex)
        {
            throw new JsonException(ex.Message, ex);
        }
    }

    public override void Write(Utf8JsonWriter writer, Difficulty value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value.ToName());
    }
}

public sealed class UtcDateTimeJsonConverter : JsonConverter<DateTime>
{
    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException("Expected ISO-8601 UTC date-time string.");
        }

        if (reader.TryGetDateTimeOffset(out DateTimeOffset dto))
        {
            return dto.UtcDateTime;
        }

        if (reader.TryGetDateTime(out DateTime dt))
        {
            return NormalizeUtc(dt);
        }

        throw new JsonException($"Invalid date-time value '{reader.GetString()}'.");
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(NormalizeUtc(value));
    }

    private static DateTime NormalizeUtc(DateTime value) => value.Kind switch
    {
        DateTimeKind.Utc => value,
        DateTimeKind.Local => value.ToUniversalTime(),
        _ => DateTime.SpecifyKind(value, DateTimeKind.Utc)
    };
}
