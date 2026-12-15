using System.Globalization;
using System.Text.Json.Serialization;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.PuzzleBank;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Api.Daily;

public static class LeaderboardEndpoints
{
    public const int DefaultLimit = 50;
    public const int MinLimit = 1;
    public const int MaxLimit = 100;

    private sealed record LeaderboardEntryResponse(
        int Rank,
        string DisplayName,
        int ElapsedSeconds,
        [property: JsonConverter(typeof(UtcDateTimeJsonConverter))] DateTime SubmittedAtUtc);

    private sealed record LeaderboardResponse(
        string Date,
        Guid DailyPuzzleId,
        string Difficulty,
        int TotalEntries,
        IReadOnlyList<LeaderboardEntryResponse> Entries);

    public static IEndpointRouteBuilder MapLeaderboardEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/leaderboard", GetLeaderboardAsync)
            .AllowAnonymous();

        return endpoints;
    }

    private static async Task<IResult> GetLeaderboardAsync(
        string? date,
        string? limit,
        AppDbContext db,
        TimeProvider timeProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var errors = new Dictionary<string, string[]>();

        DateOnly parsedDate;
        if (string.IsNullOrEmpty(date))
        {
            parsedDate = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        }
        else if (!DateOnly.TryParseExact(
            date,
            "yyyy-MM-dd",
            CultureInfo.InvariantCulture,
            DateTimeStyles.None,
            out parsedDate))
        {
            errors["date"] = ["Date must be a valid calendar date formatted as YYYY-MM-DD."];
        }

        int parsedLimit = DefaultLimit;
        if (!string.IsNullOrEmpty(limit))
        {
            if (!int.TryParse(limit, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsedLimit)
                || parsedLimit < MinLimit
                || parsedLimit > MaxLimit)
            {
                errors["limit"] = [$"Limit must be an integer between {MinLimit} and {MaxLimit}."];
            }
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var puzzle = await db.DailyPuzzles
            .AsNoTracking()
            .Where(p => p.PuzzleDate == parsedDate)
            .Select(p => new
            {
                p.Id,
                p.PuzzleDate,
                p.Difficulty
            })
            .SingleOrDefaultAsync(ct);

        if (puzzle is null)
        {
            return Results.Problem(
                title: "Daily puzzle not found",
                detail: "No daily puzzle exists for the requested date.",
                statusCode: StatusCodes.Status404NotFound);
        }

        int totalEntries = await db.DailyScores
            .AsNoTracking()
            .CountAsync(s => s.DailyPuzzleId == puzzle.Id, ct);

        var rows = await db.DailyScores
            .AsNoTracking()
            .Where(s => s.DailyPuzzleId == puzzle.Id)
            .OrderBy(s => s.ServerElapsedSeconds)
            .ThenBy(s => s.SubmittedAtUtc)
            .ThenBy(s => s.Id)
            .Take(parsedLimit)
            .Select(s => new
            {
                DisplayName = s.User.DisplayName,
                ElapsedSeconds = s.ServerElapsedSeconds,
                s.SubmittedAtUtc
            })
            .ToListAsync(ct);

        var entries = new List<LeaderboardEntryResponse>(rows.Count);
        for (int i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            entries.Add(new LeaderboardEntryResponse(
                Rank: i + 1,
                DisplayName: row.DisplayName,
                ElapsedSeconds: row.ElapsedSeconds,
                SubmittedAtUtc: row.SubmittedAtUtc));
        }

        return Results.Ok(new LeaderboardResponse(
            Date: puzzle.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DailyPuzzleId: puzzle.Id,
            Difficulty: puzzle.Difficulty,
            TotalEntries: totalEntries,
            Entries: entries));
    }
}
