using LedgerSudoku.Api.Auth;
using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.Stats;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Api.Games;

public static class GamesEndpoints
{
    private static readonly DateTime MinAllowedTimestampUtc = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly TimeSpan MaxFutureClockSkew = TimeSpan.FromMinutes(5);
    private const int DefaultPageLimit = 50;
    private const int MaxPageLimit = 100;

    public static IEndpointRouteBuilder MapGamesEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/games")
            .RequireAuthorization();

        group.MapPost("", CreateGameAsync);
        group.MapGet("", ListGamesAsync);
        group.MapGet("/stats", GetStatsAsync);
        group.MapGet("/{id:guid}", GetGameByIdAsync);

        return endpoints;
    }

    private static async Task<IResult> CreateGameAsync(
        CreateGameRequest request,
        AppDbContext db,
        ICurrentUser currentUser,
        TimeProvider timeProvider,
        CancellationToken ct)
    {
        var nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        var errors = ValidateCreateGame(request, nowUtc);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var startedAtUtc = request.StartedAtUtc.UtcDateTime;
        var finishedAtUtc = request.FinishedAtUtc.UtcDateTime;

        await UpsertUserAsync(db, currentUser.Oid, currentUser.DisplayName, nowUtc, ct);

        var game = new Game
        {
            Id = request.Id,
            UserOid = currentUser.Oid,
            Difficulty = request.Difficulty,
            Result = request.Result,
            StartedAtUtc = startedAtUtc,
            FinishedAtUtc = finishedAtUtc,
            Seconds = request.Seconds,
            Mistakes = request.Mistakes,
            HintsUsed = request.HintsUsed,
            DailyPuzzleId = null,
            ReceivedAtUtc = nowUtc
        };

        db.Games.Add(game);

        try
        {
            await db.SaveChangesAsync(ct);
            return Results.Created(
                $"/api/games/{game.Id}",
                new CreateGameResponse(game.Id, "created"));
        }
        catch (DbUpdateException ex) when (SqlExceptionHelper.IsUniqueViolation<Game>(ex, GameConstants.GamesPrimaryKeyName))
        {
            db.Entry(game).State = EntityState.Detached;

            var existing = await db.Games
                .AsNoTracking()
                .SingleOrDefaultAsync(g => g.Id == request.Id, ct);

            if (existing is not null &&
                string.Equals(existing.UserOid, currentUser.Oid, StringComparison.Ordinal) &&
                PayloadMatches(existing, request, startedAtUtc, finishedAtUtc))
            {
                return Results.Ok(new CreateGameResponse(existing.Id, "duplicate"));
            }

            return Results.Problem(
                title: "Conflict",
                detail: "A game with this id already exists.",
                statusCode: StatusCodes.Status409Conflict);
        }
    }

    private static async Task<IResult> ListGamesAsync(
        AppDbContext db,
        ICurrentUser currentUser,
        int limit = DefaultPageLimit,
        int offset = 0,
        CancellationToken ct = default)
    {
        var errors = new Dictionary<string, string[]>();
        if (limit < 1 || limit > MaxPageLimit)
        {
            errors["limit"] = [$"Limit must be between 1 and {MaxPageLimit}."];
        }

        if (offset < 0)
        {
            errors["offset"] = ["Offset must be greater than or equal to 0."];
        }

        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        var query = db.Games
            .AsNoTracking()
            .Where(g => g.UserOid == currentUser.Oid);

        var total = await query.CountAsync(ct);

        var items = await query
            .OrderByDescending(g => g.FinishedAtUtc)
            .ThenByDescending(g => g.Id)
            .Skip(offset)
            .Take(limit)
            .Select(g => new GameDto(
                g.Id,
                g.Difficulty,
                g.Result,
                g.StartedAtUtc,
                g.FinishedAtUtc,
                g.Seconds,
                g.Mistakes,
                g.HintsUsed,
                g.DailyPuzzleId,
                g.ReceivedAtUtc))
            .ToListAsync(ct);

        return Results.Ok(new PagedGamesResponse(items, total, limit, offset));
    }

    private static async Task<IResult> GetGameByIdAsync(
        Guid id,
        AppDbContext db,
        ICurrentUser currentUser,
        CancellationToken ct)
    {
        var game = await db.Games
            .AsNoTracking()
            .Where(g => g.Id == id && g.UserOid == currentUser.Oid)
            .Select(g => new GameDto(
                g.Id,
                g.Difficulty,
                g.Result,
                g.StartedAtUtc,
                g.FinishedAtUtc,
                g.Seconds,
                g.Mistakes,
                g.HintsUsed,
                g.DailyPuzzleId,
                g.ReceivedAtUtc))
            .SingleOrDefaultAsync(ct);

        return game is null ? Results.NotFound() : Results.Ok(game);
    }

    private static async Task<IResult> GetStatsAsync(
        AppDbContext db,
        ICurrentUser currentUser,
        CancellationToken ct)
    {
        var entries = await db.Games
            .AsNoTracking()
            .Where(g => g.UserOid == currentUser.Oid && g.DailyPuzzleId == null)
            .OrderBy(g => g.FinishedAtUtc)
            .ThenBy(g => g.StartedAtUtc)
            .ThenBy(g => g.Id)
            .Select(g => new GameStatEntry(
                g.Id,
                g.Difficulty,
                g.Result,
                g.Seconds,
                g.StartedAtUtc,
                g.FinishedAtUtc,
                g.DailyPuzzleId))
            .ToListAsync(ct);

        return Results.Ok(GameStatsCalculator.Compute(entries));
    }

    private static async Task UpsertUserAsync(
        AppDbContext db,
        string oid,
        string displayName,
        DateTime nowUtc,
        CancellationToken ct)
    {
        var updated = await db.Users
            .Where(u => u.Oid == oid)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(u => u.DisplayName, displayName)
                    .SetProperty(u => u.LastSeenAtUtc, nowUtc),
                ct);

        if (updated > 0)
        {
            return;
        }

        var user = new User
        {
            Oid = oid,
            DisplayName = displayName,
            CreatedAtUtc = nowUtc,
            LastSeenAtUtc = nowUtc
        };

        db.Users.Add(user);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (SqlExceptionHelper.IsUniqueViolation<User>(ex, GameConstants.UsersPrimaryKeyName))
        {
            db.Entry(user).State = EntityState.Detached;

            await db.Users
                .Where(u => u.Oid == oid)
                .ExecuteUpdateAsync(
                    setters => setters
                        .SetProperty(u => u.DisplayName, displayName)
                        .SetProperty(u => u.LastSeenAtUtc, nowUtc),
                    ct);
        }
    }

    private static Dictionary<string, string[]> ValidateCreateGame(CreateGameRequest request, DateTime nowUtc)
    {
        var errors = new Dictionary<string, string[]>();
        var maxAllowedUtc = nowUtc + MaxFutureClockSkew;

        if (request.Id == Guid.Empty)
        {
            errors["id"] = ["Id must be a non-empty GUID."];
        }

        if (string.IsNullOrWhiteSpace(request.Difficulty) || !GameConstants.ValidDifficulties.Contains(request.Difficulty))
        {
            errors["difficulty"] = [$"Difficulty must be one of: {string.Join(", ", GameConstants.OrderedDifficulties)}."];
        }

        if (string.IsNullOrWhiteSpace(request.Result) || !GameConstants.ValidResults.Contains(request.Result))
        {
            errors["result"] = [$"Result must be one of: {string.Join(", ", GameConstants.OrderedResults)}."];
        }

        if (request.Seconds < 0 || request.Seconds > GameConstants.MaxSeconds)
        {
            errors["seconds"] = [$"Seconds must be between 0 and {GameConstants.MaxSeconds}."];
        }

        if (request.Mistakes < 0 || request.Mistakes > GameConstants.MaxMistakes)
        {
            errors["mistakes"] = [$"Mistakes must be between 0 and {GameConstants.MaxMistakes}."];
        }

        if (request.HintsUsed < 0 || request.HintsUsed > GameConstants.MaxHintsUsed)
        {
            errors["hintsUsed"] = [$"HintsUsed must be between 0 and {GameConstants.MaxHintsUsed}."];
        }

        if (request.DailyPuzzleId is not null)
        {
            errors["dailyPuzzleId"] = ["DailyPuzzleId is not accepted on POST /api/games."];
        }

        var startedValid = request.StartedAtUtc != default;
        var finishedValid = request.FinishedAtUtc != default;

        if (!startedValid)
        {
            errors["startedAtUtc"] = ["StartedAtUtc is required."];
        }
        else
        {
            var startedUtc = request.StartedAtUtc.UtcDateTime;
            if (startedUtc < MinAllowedTimestampUtc || startedUtc > maxAllowedUtc)
            {
                errors["startedAtUtc"] = ["StartedAtUtc is outside the allowed time range."];
            }
        }

        if (!finishedValid)
        {
            errors["finishedAtUtc"] = ["FinishedAtUtc is required."];
        }
        else
        {
            var finishedUtc = request.FinishedAtUtc.UtcDateTime;
            if (finishedUtc < MinAllowedTimestampUtc || finishedUtc > maxAllowedUtc)
            {
                errors["finishedAtUtc"] = ["FinishedAtUtc is outside the allowed time range."];
            }
            else if (startedValid && finishedUtc < request.StartedAtUtc.UtcDateTime)
            {
                errors["finishedAtUtc"] = ["FinishedAtUtc must be on or after StartedAtUtc."];
            }
        }

        return errors;
    }

    private static bool PayloadMatches(
        Game existing,
        CreateGameRequest request,
        DateTime startedAtUtc,
        DateTime finishedAtUtc) =>
        string.Equals(existing.Difficulty, request.Difficulty, StringComparison.Ordinal) &&
        string.Equals(existing.Result, request.Result, StringComparison.Ordinal) &&
        existing.StartedAtUtc == startedAtUtc &&
        existing.FinishedAtUtc == finishedAtUtc &&
        existing.Seconds == request.Seconds &&
        existing.Mistakes == request.Mistakes &&
        existing.HintsUsed == request.HintsUsed &&
        existing.DailyPuzzleId is null;
}
