using System.Globalization;

namespace LedgerSudoku.Api.Daily;

// Optional. No Daily exists before this date, so the leaderboard can answer earlier dates without SQL.
public sealed record FirstDailyDate(DateOnly? Value)
{
    public const string ConfigKey = "DailyPuzzle:FirstDate";

    public static FirstDailyDate Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        string? value = configuration[ConfigKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return new FirstDailyDate(Value: null);
        }

        if (!DateOnly.TryParseExact(
            value,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out DateOnly date))
        {
            throw new InvalidOperationException(
                $"'{ConfigKey}' must be a valid calendar date formatted as YYYY-MM-DD.");
        }

        return new FirstDailyDate(date);
    }
}
