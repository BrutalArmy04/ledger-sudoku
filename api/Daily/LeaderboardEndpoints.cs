using System.Globalization;
using System.Text.Json.Serialization;
using LedgerSudoku.Core.PuzzleBank;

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
        DailyReadCache readCache,
        FirstDailyDate firstDailyDate,
        TimeProvider timeProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var errors = new Dictionary<string, string[]>();

        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        DateOnly parsedDate;
        if (string.IsNullOrEmpty(date))
        {
            parsedDate = today;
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

        LeaderboardSnapshot? leaderboard = parsedDate > today || parsedDate < firstDailyDate.Value
            ? null
            : await readCache.GetLeaderboardAsync(parsedDate, ct);

        if (leaderboard is null)
        {
            return Results.Problem(
                title: "Daily puzzle not found",
                detail: "No daily puzzle exists for the requested date.",
                statusCode: StatusCodes.Status404NotFound);
        }

        int entryCount = Math.Min(parsedLimit, leaderboard.TopRows.Count);
        var entries = new List<LeaderboardEntryResponse>(entryCount);
        for (int i = 0; i < entryCount; i++)
        {
            LeaderboardRow row = leaderboard.TopRows[i];
            entries.Add(new LeaderboardEntryResponse(
                Rank: i + 1,
                DisplayName: row.DisplayName,
                ElapsedSeconds: row.ElapsedSeconds,
                SubmittedAtUtc: row.SubmittedAtUtc));
        }

        return Results.Ok(new LeaderboardResponse(
            Date: leaderboard.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            DailyPuzzleId: leaderboard.DailyPuzzleId,
            Difficulty: leaderboard.Difficulty,
            TotalEntries: leaderboard.TotalEntries,
            Entries: entries));
    }
}
