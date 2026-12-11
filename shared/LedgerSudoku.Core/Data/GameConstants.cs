namespace LedgerSudoku.Core.Data;

public static class GameConstants
{
    public const int MaxOidLength = 64;
    public const int MaxDisplayNameLength = 100;
    public const int MaxDifficultyLength = 16;
    public const int MaxResultLength = 16;

    public const int MaxSeconds = 604_800; // 7 days
    public const int MaxMistakes = 10_000;
    public const int MaxHintsUsed = 81;

    public const string UsersPrimaryKeyName = "PK_Users";
    public const string GamesPrimaryKeyName = "PK_Games";

    public const string ResultWon = "Won";
    public const string ResultAbandoned = "Abandoned";

    public static readonly IReadOnlyList<string> OrderedDifficulties =
    [
        "Easy",
        "Medium",
        "Hard",
        "Expert",
        "Master"
    ];

    public static readonly IReadOnlySet<string> ValidDifficulties =
        new HashSet<string>(OrderedDifficulties, StringComparer.Ordinal);

    public static readonly IReadOnlyList<string> OrderedResults =
    [
        ResultWon,
        ResultAbandoned
    ];

    public static readonly IReadOnlySet<string> ValidResults =
        new HashSet<string>(OrderedResults, StringComparer.Ordinal);
}
