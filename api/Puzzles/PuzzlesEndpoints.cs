using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Engine;
using LedgerSudoku.Core.PuzzleBank;

namespace LedgerSudoku.Api.Puzzles;

public static class PuzzlesEndpoints
{
    private sealed record PuzzleResponse(
        Guid PuzzleId,
        string Difficulty,
        int ClueCount,
        string Clues,
        string Solution);

    public static IEndpointRouteBuilder MapPuzzlesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/puzzles/{difficulty}", GetPuzzleAsync)
            .AllowAnonymous();

        return endpoints;
    }

    private static async Task<IResult> GetPuzzleAsync(
        string difficulty,
        PuzzleBankReader reader,
        HttpContext httpContext,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(difficulty) || !GameConstants.ValidDifficulties.Contains(difficulty))
        {
            var errors = new Dictionary<string, string[]>
            {
                ["difficulty"] = [$"Difficulty must be one of: {string.Join(", ", GameConstants.OrderedDifficulties)}."]
            };
            return Results.ValidationProblem(errors);
        }

        Difficulty parsed = DifficultyExtensions.ParseDifficulty(difficulty);
        BankPuzzle? puzzle = await reader.GetRandomAsync(parsed, ct);

        httpContext.Response.Headers.CacheControl = "no-store";

        if (puzzle is null)
        {
            return Results.Problem(
                title: "Puzzle bank unavailable",
                detail: "No puzzles are currently available for the requested difficulty.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        return Results.Ok(new PuzzleResponse(
            PuzzleId: puzzle.PuzzleId,
            Difficulty: puzzle.Difficulty.ToName(),
            ClueCount: puzzle.ClueCount,
            Clues: puzzle.Clues,
            Solution: puzzle.Solution));
    }
}
