using LedgerSudoku.Core.Engine;
using Xunit;

namespace LedgerSudoku.Tests.Engine;

public sealed class PuzzleGeneratorTests
{
    public static TheoryData<Difficulty, int> DifficultyAndSeeds()
    {
        var data = new TheoryData<Difficulty, int>();
        foreach (Difficulty difficulty in Enum.GetValues<Difficulty>())
        {
            for (int seed = 1; seed <= 3; seed++)
            {
                data.Add(difficulty, seed);
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(DifficultyAndSeeds))]
    public void Generate_SatisfiesAllInvariants(Difficulty requested, int seed)
    {
        var generator = new PuzzleGenerator(new Random(seed));
        GeneratedPuzzle result = generator.Generate(requested);

        Assert.Equal(Board.CellCount, result.Puzzle.Length);
        Assert.Equal(Board.CellCount, result.Solution.Length);

        // Unique solution
        Assert.Equal(1, BacktrackingSolver.CountSolutions(result.Puzzle, 2));

        // Solution is complete and conflict-free
        Assert.True(Board.IsComplete(result.Solution));
        Assert.False(Board.HasConflicts(result.Solution));

        // Every given matches the solution at that index
        for (int i = 0; i < Board.CellCount; i++)
        {
            if (result.Puzzle[i] != 0)
            {
                Assert.Equal(result.Solution[i], result.Puzzle[i]);
            }
        }

        // Backtracking solver reproduces the exact solution
        Assert.True(BacktrackingSolver.TrySolve(result.Puzzle, out int[]? solved));
        Assert.Equal(result.Solution, solved);

        // Difficulty matches DifficultyGrader.Grade(Puzzle)
        Assert.Equal(DifficultyGrader.Grade(result.Puzzle), result.Difficulty);

        // ClueCount matches Board.CountClues and respects refinement dig floor
        Assert.Equal(Board.CountClues(result.Puzzle), result.ClueCount);
        int minAllowedClues = DifficultyGrader.MinCluesByDifficulty[requested] - 4;
        Assert.True(
            result.ClueCount >= minAllowedClues,
            $"[{requested}, seed={seed}] ClueCount {result.ClueCount} < {minAllowedClues}");
    }

    [Fact]
    public void Generate_SameSeedTwice_ProducesIdenticalPuzzleAndSolution_AndHasNoHiddenState()
    {
        // Interleave work on a separate generator to confirm Random is the only state.
        var first = new PuzzleGenerator(new Random(42)).Generate(Difficulty.Hard);
        _ = new PuzzleGenerator(new Random(999)).Generate(Difficulty.Expert);
        var second = new PuzzleGenerator(new Random(42)).Generate(Difficulty.Hard);

        Assert.Equal(first.Puzzle, second.Puzzle);
        Assert.Equal(first.Solution, second.Solution);
        Assert.Equal(first.Difficulty, second.Difficulty);
        Assert.Equal(first.ClueCount, second.ClueCount);
    }

    [Fact]
    public void Generate_DifferentSeeds_DoNotProduceAllIdenticalResults()
    {
        var puzzles = new HashSet<string>(StringComparer.Ordinal);
        var solutions = new HashSet<string>(StringComparer.Ordinal);

        for (int seed = 1; seed <= 3; seed++)
        {
            var generated = new PuzzleGenerator(new Random(seed)).Generate(Difficulty.Medium);
            puzzles.Add(GridFormat.Format(generated.Puzzle));
            solutions.Add(GridFormat.Format(generated.Solution));
        }

        Assert.True(puzzles.Count > 1, "Expected seeds 1..3 not to produce all identical puzzles.");
        Assert.True(solutions.Count > 1, "Expected seeds 1..3 not to produce all identical solutions.");
    }

    [Fact]
    public void GenerateOnce_SatisfiesInvariantsAndDeterminism()
    {
        var first = new PuzzleGenerator(new Random(7)).GenerateOnce(Difficulty.Easy);
        var second = new PuzzleGenerator(new Random(7)).GenerateOnce(Difficulty.Easy);

        Assert.Equal(first.Puzzle, second.Puzzle);
        Assert.Equal(first.Solution, second.Solution);
        Assert.Equal(1, BacktrackingSolver.CountSolutions(first.Puzzle, 2));
        Assert.Equal(DifficultyGrader.Grade(first.Puzzle), first.Difficulty);
        Assert.Equal(Board.CountClues(first.Puzzle), first.ClueCount);
    }

    [Fact]
    public void ConstructorAndMethods_RejectInvalidArguments()
    {
        Assert.Throws<ArgumentNullException>(() => new PuzzleGenerator(null!));

        var generator = new PuzzleGenerator(new Random(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.Generate((Difficulty)999));
        Assert.Throws<ArgumentOutOfRangeException>(() => generator.GenerateOnce((Difficulty)999));
    }
}
