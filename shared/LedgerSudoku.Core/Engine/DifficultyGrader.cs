namespace LedgerSudoku.Core.Engine;

public enum Difficulty
{
    Easy = 0,
    Medium = 1,
    Hard = 2,
    Expert = 3,
    Master = 4
}

public static class DifficultyExtensions
{
    public static string ToName(this Difficulty difficulty) => difficulty switch
    {
        Difficulty.Easy => "Easy",
        Difficulty.Medium => "Medium",
        Difficulty.Hard => "Hard",
        Difficulty.Expert => "Expert",
        Difficulty.Master => "Master",
        _ => throw new ArgumentOutOfRangeException(nameof(difficulty), difficulty, "Unknown difficulty.")
    };

    public static Difficulty ParseDifficulty(string name) => name switch
    {
        "Easy" => Difficulty.Easy,
        "Medium" => Difficulty.Medium,
        "Hard" => Difficulty.Hard,
        "Expert" => Difficulty.Expert,
        "Master" => Difficulty.Master,
        _ => throw new ArgumentException($"Unknown difficulty '{name}'.", nameof(name))
    };
}

public static class DifficultyGrader
{
    public static readonly IReadOnlyDictionary<Difficulty, int> MinCluesByDifficulty =
        new Dictionary<Difficulty, int>
        {
            [Difficulty.Easy] = 38,
            [Difficulty.Medium] = 32,
            [Difficulty.Hard] = 28,
            [Difficulty.Expert] = 24,
            [Difficulty.Master] = 17
        };

    public static readonly IReadOnlyDictionary<string, int> TechniqueTier =
        new Dictionary<string, int>(StringComparer.Ordinal)
        {
            [LogicalSolver.NakedSingle] = 0,
            [LogicalSolver.HiddenSingle] = 0,
            [LogicalSolver.NakedPairs] = 1,
            [LogicalSolver.PointingPairs] = 2
        };

    private static readonly Difficulty[] TierNames =
    [
        Difficulty.Easy,
        Difficulty.Medium,
        Difficulty.Hard,
        Difficulty.Expert
    ];

    private static readonly (Difficulty Difficulty, int MinClues)[] DifficultyOrder =
    [
        (Difficulty.Easy, 38),
        (Difficulty.Medium, 32),
        (Difficulty.Hard, 28),
        (Difficulty.Expert, 24),
        (Difficulty.Master, 17)
    ];

    public static Difficulty Parse(string name) => DifficultyExtensions.ParseDifficulty(name);

    public static Difficulty Grade(int[] grid)
    {
        Board.ValidateGrid(grid);
        var (solved, techniques) = LogicalSolver.LogicalSolve(grid);
        int clueCount = Board.CountClues(grid);

        if (!solved)
        {
            return Difficulty.Master;
        }

        int maxTier = 0;
        foreach (string tech in techniques)
        {
            int tier = TechniqueTier.TryGetValue(tech, out int t) ? t : 0;
            if (tier > maxTier)
            {
                maxTier = tier;
            }
        }

        Difficulty techniqueDifficulty = (uint)maxTier < (uint)TierNames.Length
            ? TierNames[maxTier]
            : Difficulty.Expert;

        Difficulty clueDifficulty = Difficulty.Master;
        for (int i = 0; i < DifficultyOrder.Length; i++)
        {
            if (clueCount >= DifficultyOrder[i].MinClues)
            {
                clueDifficulty = DifficultyOrder[i].Difficulty;
                break;
            }
        }

        return techniqueDifficulty > clueDifficulty ? techniqueDifficulty : clueDifficulty;
    }
}
