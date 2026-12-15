using LedgerSudoku.Core.Engine;

namespace LedgerSudoku.Core.PuzzleBank;

public static class PuzzleBankContainers
{
    public const string ManifestBlobName = "manifest.json";

    public static readonly IReadOnlyList<Difficulty> AllDifficulties =
    [
        Difficulty.Easy,
        Difficulty.Medium,
        Difficulty.Hard,
        Difficulty.Expert,
        Difficulty.Master
    ];

    public static string GetContainerName(Difficulty difficulty) => difficulty switch
    {
        Difficulty.Easy => "puzzles-easy",
        Difficulty.Medium => "puzzles-medium",
        Difficulty.Hard => "puzzles-hard",
        Difficulty.Expert => "puzzles-expert",
        Difficulty.Master => "puzzles-master",
        _ => throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "Unknown difficulty.")
    };

    public static string GetPuzzleBlobName(Guid puzzleId) => $"{puzzleId:D}.json";
}
