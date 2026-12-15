using System.Net;
using System.Text.Json;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.PuzzleBank;
using LedgerSudoku.Tests.PuzzleBank;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Xunit;

namespace LedgerSudoku.Tests;

public sealed class PuzzlesEndpointTests
{
    private static readonly DateTime SeededUtc = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task GetPuzzle_Master_Returns200WithExactFivePropertiesAndNoStoreWithoutAuth()
    {
        var store = new InMemoryPuzzleBankStore();
        GeneratedPuzzle generated = GenerateMasterPuzzle();
        Guid puzzleId = Guid.CreateVersion7(new DateTimeOffset(SeededUtc));
        var seeded = new BankPuzzle(
            PuzzleId: puzzleId,
            Difficulty: Difficulty.Master,
            ClueCount: generated.ClueCount,
            Clues: GridFormat.Format(generated.Puzzle),
            Solution: GridFormat.Format(generated.Solution),
            GeneratedAtUtc: SeededUtc,
            GenerationMs: 42);

        string container = PuzzleBankContainers.GetContainerName(Difficulty.Master);
        string blobName = PuzzleBankContainers.GetPuzzleBlobName(puzzleId);
        await store.UploadPuzzleAsync(container, blobName, seeded);
        await store.WriteManifestAsync(container, new PuzzleManifest
        {
            Difficulty = Difficulty.Master,
            UpdatedAtUtc = SeededUtc,
            Blobs = [blobName]
        });

        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient();

        // No Authorization header — endpoint is anonymous
        using var response = await client.GetAsync("/api/puzzles/Master");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);

        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        JsonElement root = doc.RootElement;

        string[] propertyNames = root.EnumerateObject()
            .Select(p => p.Name)
            .OrderBy(n => n, StringComparer.Ordinal)
            .ToArray();

        Assert.Equal(
            ["clueCount", "clues", "difficulty", "puzzleId", "solution"],
            propertyNames);

        Assert.Equal(puzzleId, root.GetProperty("puzzleId").GetGuid());
        Assert.Equal("Master", root.GetProperty("difficulty").GetString());
        Assert.Equal(seeded.ClueCount, root.GetProperty("clueCount").GetInt32());

        string clues = root.GetProperty("clues").GetString()!;
        string solution = root.GetProperty("solution").GetString()!;
        Assert.Equal(Board.CellCount, clues.Length);
        Assert.Equal(Board.CellCount, solution.Length);
        Assert.Equal(seeded.Clues, clues);
        Assert.Equal(seeded.Solution, solution);

        int[] parsedClues = GridFormat.Parse(clues);
        int[] parsedSolution = GridFormat.Parse(solution);
        Assert.True(Board.IsComplete(parsedSolution));
        Assert.False(Board.HasConflicts(parsedSolution));
        Assert.Equal(1, BacktrackingSolver.CountSolutions(parsedClues, 2));
        for (int i = 0; i < Board.CellCount; i++)
        {
            if (parsedClues[i] != 0)
            {
                Assert.Equal(parsedSolution[i], parsedClues[i]);
            }
        }
    }

    [Theory]
    [InlineData("Invalid")]
    [InlineData("master")]
    public async Task GetPuzzle_InvalidDifficulty_Returns400ValidationProblem(string difficulty)
    {
        var store = new InMemoryPuzzleBankStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync($"/api/puzzles/{difficulty}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.True(doc.RootElement.GetProperty("errors").TryGetProperty("difficulty", out _));
    }

    [Fact]
    public async Task GetPuzzle_EmptyTier_Returns503ProblemDetailsWithNoStore()
    {
        var store = new InMemoryPuzzleBankStore();
        await using var factory = CreateFactory(store);
        using var client = factory.CreateClient();

        using var response = await client.GetAsync("/api/puzzles/Master");

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);

        string json = await response.Content.ReadAsStringAsync();
        using JsonDocument doc = JsonDocument.Parse(json);
        Assert.Equal(503, doc.RootElement.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(doc.RootElement.GetProperty("title").GetString()));
        Assert.DoesNotContain("Exception", json, StringComparison.OrdinalIgnoreCase);
    }

    private static WebApplicationFactory<Program> CreateFactory(InMemoryPuzzleBankStore store) =>
        new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.ConfigureTestServices(services =>
                {
                    services.RemoveAll<IPuzzleBankStore>();
                    services.AddSingleton<IPuzzleBankStore>(store);
                });
            });

    private static GeneratedPuzzle GenerateMasterPuzzle()
    {
        var generator = new PuzzleGenerator(new Random(42));
        for (int i = 0; i < 50; i++)
        {
            GeneratedPuzzle candidate = generator.Generate(Difficulty.Master);
            if (candidate.Difficulty == Difficulty.Master)
            {
                return candidate;
            }
        }

        throw new InvalidOperationException("Failed to generate a Master puzzle for test setup.");
    }
}
