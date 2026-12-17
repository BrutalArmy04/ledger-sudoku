using System.Text.Json;
using LedgerSudoku.Core.Engine;
using Xunit;

namespace LedgerSudoku.Tests.Engine;

public sealed class SolverTests
{
    private const string SamplePuzzle =
        "000000010400000000020000000000050407008000300001090000300400200050100000000806000";

    private const string SampleSolved =
        "693784512487512936125963874932651487568247391741398625319475268856129743274836159";

    [Fact]
    public void PublicSolverAndGraderMethods_DoNotMutateInputGrid()
    {
        int[] original = GridFormat.Parse(SamplePuzzle);
        int[] grid = Board.CloneGrid(original);

        _ = BacktrackingSolver.CountSolutions(grid, cap: 2);
        Assert.Equal(original, grid);

        bool solved = BacktrackingSolver.TrySolve(grid, out int[]? solution);
        Assert.True(solved);
        Assert.NotNull(solution);
        Assert.Equal(original, grid);
        Assert.NotSame(grid, solution);

        _ = LogicalSolver.LogicalSolve(grid);
        Assert.Equal(original, grid);

        _ = DifficultyGrader.Grade(grid);
        Assert.Equal(original, grid);
    }

    [Fact]
    public void TrySolve_ReturnsFalseAndNullOnUnsolvableFixture()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "engine-parity", "edge-cases.json");
        using var doc = JsonDocument.Parse(File.ReadAllText(path));

        string? unsolvablePuzzle = null;
        foreach (var element in doc.RootElement.GetProperty("fixtures").EnumerateArray())
        {
            if (element.GetProperty("id").GetString() == "unsolvable-001")
            {
                unsolvablePuzzle = element.GetProperty("puzzle").GetString();
                break;
            }
        }

        Assert.NotNull(unsolvablePuzzle);
        int[] original = GridFormat.Parse(unsolvablePuzzle);
        int[] grid = Board.CloneGrid(original);

        bool solved = BacktrackingSolver.TrySolve(grid, out int[]? solution);

        Assert.False(solved);
        Assert.Null(solution);
        Assert.Equal(original, grid);
    }

    [Fact]
    public void BacktrackingSolver_CompleteGrid_MirrorsJsBehaviour()
    {
        int[] complete = GridFormat.Parse(SampleSolved);

        Assert.Equal(1, BacktrackingSolver.CountSolutions(complete, cap: 2));
        Assert.Equal(0, BacktrackingSolver.CountSolutions(complete, cap: 0));

        Assert.True(BacktrackingSolver.TrySolve(complete, out int[]? solution));
        Assert.NotNull(solution);
        Assert.Equal(complete, solution);
        Assert.NotSame(complete, solution);
    }
}
