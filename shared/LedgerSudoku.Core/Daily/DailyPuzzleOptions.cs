namespace LedgerSudoku.Core.Daily;

public sealed class DailyPuzzleOptions
{
    public const string SectionName = "DailyPuzzle";

    public string Difficulty { get; set; } = "Hard";

    public bool CreateContainer { get; set; }

    public int MaxGenerationAttempts { get; set; } = 20;
}
