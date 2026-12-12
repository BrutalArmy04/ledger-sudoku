using System.Text.Json;
using LedgerSudoku.Core.Engine;
using Xunit;

namespace LedgerSudoku.Tests.Engine;

public sealed class EngineParityTests
{
    private static readonly JsonSerializerOptions FixtureJsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private sealed record EngineFixtureDocument(
        int SchemaVersion,
        string GeneratedBy,
        IReadOnlyList<EngineFixtureEntry> Fixtures);

    private sealed record EngineFixtureEntry(
        string Id,
        string Puzzle,
        int ClueCount,
        int SolutionCount,
        string? Solution,
        bool LogicalSolved,
        IReadOnlyList<string> Techniques,
        string Difficulty);

    private static readonly Lazy<IReadOnlyDictionary<string, EngineFixtureEntry>> PuzzleFixtures =
        new(() => LoadFixtures("puzzles.json"));

    private static readonly Lazy<IReadOnlyDictionary<string, EngineFixtureEntry>> EdgeCaseFixtures =
        new(() => LoadFixtures("edge-cases.json"));

    public static TheoryData<string> PuzzleIds() => BuildIds(PuzzleFixtures.Value);

    public static TheoryData<string> EdgeCaseIds() => BuildIds(EdgeCaseFixtures.Value);

    [Fact]
    public void Fixtures_HaveExpectedCounts()
    {
        Assert.Equal(200, PuzzleFixtures.Value.Count);
        Assert.Equal(33, EdgeCaseFixtures.Value.Count);
    }

    [Theory]
    [MemberData(nameof(PuzzleIds))]
    public void PuzzlesJson_MatchesJsEngine(string id)
    {
        AssertParity(PuzzleFixtures.Value[id]);
    }

    [Theory]
    [MemberData(nameof(EdgeCaseIds))]
    public void EdgeCasesJson_MatchesJsEngine(string id)
    {
        AssertParity(EdgeCaseFixtures.Value[id]);
    }

    private static void AssertParity(EngineFixtureEntry entry)
    {
        string id = entry.Id;
        int[] grid = GridFormat.Parse(entry.Puzzle);

        int actualClueCount = Board.CountClues(grid);
        Assert.True(
            actualClueCount == entry.ClueCount,
            $"[{id}] clueCount: expected {entry.ClueCount}, got {actualClueCount}");

        int actualSolutionCount = BacktrackingSolver.CountSolutions(grid, cap: 2);
        Assert.True(
            actualSolutionCount == entry.SolutionCount,
            $"[{id}] solutionCount: expected {entry.SolutionCount}, got {actualSolutionCount}");

        bool solved = BacktrackingSolver.TrySolve(grid, out int[]? solvedGrid);
        string? actualSolution = solved ? GridFormat.Format(solvedGrid!) : null;
        Assert.True(
            solved == (entry.SolutionCount >= 1),
            $"[{id}] solution: TrySolve returned {solved}, expected {entry.SolutionCount >= 1}");
        Assert.True(
            string.Equals(actualSolution, entry.Solution, StringComparison.Ordinal),
            $"[{id}] solution: expected '{entry.Solution ?? "<null>"}', got '{actualSolution ?? "<null>"}'");

        var logicalResult = LogicalSolver.LogicalSolve(grid);
        Assert.True(
            logicalResult.Solved == entry.LogicalSolved,
            $"[{id}] logicalSolved: expected {entry.LogicalSolved}, got {logicalResult.Solved}");

        var expectedTechniques = new HashSet<string>(entry.Techniques, StringComparer.Ordinal);
        if (!logicalResult.Techniques.SetEquals(expectedTechniques))
        {
            string expectedList = string.Join(", ", entry.Techniques.OrderBy(t => t, StringComparer.Ordinal));
            string actualList = string.Join(", ", logicalResult.Techniques.OrderBy(t => t, StringComparer.Ordinal));
            Assert.Fail($"[{id}] techniques: expected [{expectedList}], got [{actualList}]");
        }

        string actualDifficulty = DifficultyGrader.Grade(grid).ToName();
        Assert.True(
            string.Equals(actualDifficulty, entry.Difficulty, StringComparison.Ordinal),
            $"[{id}] difficulty: expected '{entry.Difficulty}', got '{actualDifficulty}'");
    }

    private static IReadOnlyDictionary<string, EngineFixtureEntry> LoadFixtures(string fileName)
    {
        string path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "engine-parity", fileName);
        string json = File.ReadAllText(path);
        var doc = JsonSerializer.Deserialize<EngineFixtureDocument>(json, FixtureJsonOptions)
            ?? throw new InvalidOperationException($"Failed to load engine parity fixture from '{path}'.");

        var map = new Dictionary<string, EngineFixtureEntry>(doc.Fixtures.Count, StringComparer.Ordinal);
        foreach (var entry in doc.Fixtures)
        {
            map.Add(entry.Id, entry);
        }

        return map;
    }

    private static TheoryData<string> BuildIds(IReadOnlyDictionary<string, EngineFixtureEntry> fixtures)
    {
        var data = new TheoryData<string>();
        foreach (string id in fixtures.Keys)
        {
            data.Add(id);
        }

        return data;
    }
}
