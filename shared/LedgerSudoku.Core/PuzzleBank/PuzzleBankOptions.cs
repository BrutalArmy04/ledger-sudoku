namespace LedgerSudoku.Core.PuzzleBank;

public sealed class PuzzleBankOptions
{
    public const string SectionName = "PuzzleBank";

    public int TargetPerDifficulty { get; set; } = 20;

    public int RotatePerRun { get; set; } = 5;

    public int MaxGenerationsPerRun { get; set; } = 500;

    public bool CreateContainers { get; set; }

    public TimeSpan CacheTtl { get; set; } = TimeSpan.FromMinutes(3);
}
