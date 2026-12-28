using System.Globalization;
using System.Text.Json.Serialization;
using LedgerSudoku.Api.Auth;
using LedgerSudoku.Api.Messaging;
using LedgerSudoku.Core.Daily;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using LedgerSudoku.Core.PuzzleBank;
using LedgerSudoku.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Api.Daily;

public static class DailyEndpoints
{
    private const string GenericTokenError = "Invalid or expired daily puzzle token.";

    private sealed record DailyMetadataResponse(
        Guid DailyPuzzleId,
        string Date,
        string Difficulty,
        int ClueCount);

    private sealed record DailyStartResponse(
        Guid DailyPuzzleId,
        string Date,
        string Difficulty,
        int ClueCount,
        string Clues,
        [property: JsonConverter(typeof(UtcDateTimeJsonConverter))] DateTime StartedAtUtc,
        [property: JsonConverter(typeof(UtcDateTimeJsonConverter))] DateTime ExpiresAtUtc,
        string Token,
        bool Completed);

    private sealed record DailySubmitRequest(
        Guid GameId,
        Guid DailyPuzzleId,
        string Token,
        string SubmittedGrid,
        int ClientSeconds);

    private sealed record DailySubmitResponse(
        Guid GameId,
        Guid DailyPuzzleId,
        string Status,
        int ServerElapsedSeconds);

    private sealed record DailyStatusResponse(
        Guid GameId,
        Guid DailyPuzzleId,
        string Status,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? ServerElapsedSeconds,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] DateTime? VerifiedAtUtc);

    public static IEndpointRouteBuilder MapDailyEndpoints(this IEndpointRouteBuilder endpoints)
    {
        var group = endpoints.MapGroup("/api/daily");

        group.MapGet("", GetDailyAsync)
            .AllowAnonymous();

        group.MapPost("/start", StartDailyAsync)
            .RequireAuthorization();

        group.MapPost("/submit", SubmitDailyAsync)
            .RequireAuthorization();

        group.MapGet("/status/{gameId:guid}", GetDailyStatusAsync)
            .RequireAuthorization();

        return endpoints;
    }

    private static async Task<IResult> GetDailyAsync(
        DailyReadCache readCache,
        TimeProvider timeProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        DateOnly today = DateOnly.FromDateTime(timeProvider.GetUtcNow().UtcDateTime);
        DailyMetadata? puzzle = await readCache.GetDailyAsync(today, ct);

        if (puzzle is null)
        {
            return Results.Problem(
                title: "Daily puzzle unavailable",
                detail: "Today's daily puzzle has not been generated yet.",
                statusCode: StatusCodes.Status404NotFound);
        }

        return Results.Ok(new DailyMetadataResponse(
            DailyPuzzleId: puzzle.Id,
            Date: puzzle.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            Difficulty: puzzle.Difficulty,
            ClueCount: puzzle.ClueCount));
    }

    private static async Task<IResult> StartDailyAsync(
        AppDbContext db,
        ICurrentUser currentUser,
        HmacTokenService hmacTokenService,
        TimeProvider timeProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        DateOnly today = DateOnly.FromDateTime(nowUtc);

        var puzzle = await db.DailyPuzzles
            .AsNoTracking()
            .Where(p => p.PuzzleDate == today)
            .Select(p => new
            {
                p.Id,
                p.PuzzleDate,
                p.Difficulty,
                p.ClueCount,
                p.Clues
            })
            .SingleOrDefaultAsync(ct);

        if (puzzle is null)
        {
            return Results.Problem(
                title: "Daily puzzle unavailable",
                detail: "Today's daily puzzle has not been generated yet.",
                statusCode: StatusCodes.Status404NotFound);
        }

        await UserUpserter.UpsertAsync(db, currentUser.Oid, currentUser.DisplayName, nowUtc, ct);

        DailyAttempt? attempt = await db.DailyAttempts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.DailyPuzzleId == puzzle.Id && a.UserOid == currentUser.Oid,
                ct);

        if (attempt is null)
        {
            // Read the clock again: the calls above can wait over a minute for a paused database,
            // and that wait must not count as playing time. The puzzle stays the one chosen above,
            // even if UTC midnight has passed since then.
            DateTime startedAtUtc = TruncateToSeconds(timeProvider.GetUtcNow().UtcDateTime);
            var created = new DailyAttempt
            {
                DailyPuzzleId = puzzle.Id,
                UserOid = currentUser.Oid,
                StartedAtUtc = startedAtUtc
            };

            db.DailyAttempts.Add(created);
            try
            {
                await db.SaveChangesAsync(ct);
                attempt = created;
            }
            catch (DbUpdateException ex) when (SqlExceptionHelper.IsUniqueViolation<DailyAttempt>(
                ex,
                DailyConstants.DailyAttemptsPrimaryKeyName))
            {
                db.ChangeTracker.Clear();
                attempt = await db.DailyAttempts
                    .AsNoTracking()
                    .SingleAsync(
                        a => a.DailyPuzzleId == puzzle.Id && a.UserOid == currentUser.Oid,
                        ct);
            }
        }

        long iat = new DateTimeOffset(attempt.StartedAtUtc, TimeSpan.Zero).ToUnixTimeSeconds();
        long exp = iat + (long)HmacTokenService.DefaultTokenLifetime.TotalSeconds;
        string dateStr = puzzle.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

        var payload = new DailyTokenPayload(
            Version: HmacTokenService.CurrentVersion,
            DailyPuzzleId: puzzle.Id,
            UserOid: currentUser.Oid,
            PuzzleDate: dateStr,
            IssuedAtEpochSeconds: iat,
            ExpiresAtEpochSeconds: exp);

        string token = hmacTokenService.Create(payload);
        DateTime expiresAtUtc = DateTimeOffset.FromUnixTimeSeconds(exp).UtcDateTime;

        bool completed = await db.DailyScores
            .AsNoTracking()
            .AnyAsync(s => s.DailyPuzzleId == puzzle.Id && s.UserOid == currentUser.Oid, ct);

        return Results.Ok(new DailyStartResponse(
            DailyPuzzleId: puzzle.Id,
            Date: dateStr,
            Difficulty: puzzle.Difficulty,
            ClueCount: puzzle.ClueCount,
            Clues: puzzle.Clues,
            StartedAtUtc: attempt.StartedAtUtc,
            ExpiresAtUtc: expiresAtUtc,
            Token: token,
            Completed: completed));
    }

    private static async Task<IResult> SubmitDailyAsync(
        DailySubmitRequest request,
        AppDbContext db,
        ICurrentUser currentUser,
        HmacTokenService hmacTokenService,
        IResultPublisher publisher,
        TimeProvider timeProvider,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var errors = ValidateSubmitRequest(request);
        if (errors.Count > 0)
        {
            return Results.ValidationProblem(errors);
        }

        DateTime nowUtc = timeProvider.GetUtcNow().UtcDateTime;
        TokenCheck tokenCheck = hmacTokenService.Verify(
            request.Token,
            request.DailyPuzzleId,
            currentUser.Oid,
            nowUtc);

        if (!tokenCheck.IsValid || tokenCheck.Payload is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["token"] = [GenericTokenError]
            });
        }

        DailyAttempt? attempt = await db.DailyAttempts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.DailyPuzzleId == request.DailyPuzzleId && a.UserOid == currentUser.Oid,
                ct);

        if (attempt is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["dailyPuzzleId"] = ["No active daily attempt found for this puzzle."]
            });
        }

        long storedIat = new DateTimeOffset(attempt.StartedAtUtc, TimeSpan.Zero).ToUnixTimeSeconds();
        if (tokenCheck.Payload.IssuedAtEpochSeconds != storedIat)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["token"] = [GenericTokenError]
            });
        }

        var puzzle = await db.DailyPuzzles
            .AsNoTracking()
            .Where(p => p.Id == request.DailyPuzzleId)
            .Select(p => new { p.Id, p.PuzzleDate })
            .SingleOrDefaultAsync(ct);

        if (puzzle is null)
        {
            return Results.ValidationProblem(new Dictionary<string, string[]>
            {
                ["dailyPuzzleId"] = ["Daily puzzle not found."]
            });
        }

        bool alreadyScored = await db.DailyScores
            .AsNoTracking()
            .AnyAsync(s => s.DailyPuzzleId == request.DailyPuzzleId && s.UserOid == currentUser.Oid, ct);

        if (alreadyScored)
        {
            return Results.Problem(
                title: "Conflict",
                detail: "A verified score already exists for this daily puzzle.",
                statusCode: StatusCodes.Status409Conflict);
        }

        int serverElapsedSeconds = (int)Math.Max(0, Math.Floor((nowUtc - attempt.StartedAtUtc).TotalSeconds));

        await db.DailyAttempts
            .Where(a => a.DailyPuzzleId == request.DailyPuzzleId && a.UserOid == currentUser.Oid)
            .ExecuteUpdateAsync(
                setters => setters
                    .SetProperty(a => a.SubmittedGameId, request.GameId)
                    .SetProperty(a => a.RejectedAtUtc, (DateTime?)null),
                ct);

        var message = new GameResultMessage
        {
            SchemaVersion = GameResultMessage.CurrentSchemaVersion,
            GameId = request.GameId,
            UserOid = currentUser.Oid,
            DisplayName = currentUser.DisplayName,
            DailyPuzzleId = puzzle.Id,
            PuzzleDate = puzzle.PuzzleDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            SubmittedGrid = request.SubmittedGrid,
            StartedAtUtc = attempt.StartedAtUtc,
            SubmittedAtUtc = nowUtc,
            ServerElapsedSeconds = serverElapsedSeconds,
            ClientSeconds = request.ClientSeconds
        };

        await publisher.PublishAsync(message, ct);

        return Results.Accepted(
            value: new DailySubmitResponse(
                GameId: request.GameId,
                DailyPuzzleId: puzzle.Id,
                Status: "queued",
                ServerElapsedSeconds: serverElapsedSeconds));
    }

    private static async Task<IResult> GetDailyStatusAsync(
        Guid gameId,
        AppDbContext db,
        ICurrentUser currentUser,
        DailyReadCache readCache,
        HttpContext httpContext,
        CancellationToken ct)
    {
        httpContext.Response.Headers.CacheControl = "no-store";

        var score = await db.DailyScores
            .AsNoTracking()
            .Where(s => s.GameId == gameId && s.UserOid == currentUser.Oid)
            .Select(s => new
            {
                s.GameId,
                s.DailyPuzzleId,
                s.ServerElapsedSeconds,
                s.VerifiedAtUtc,
                s.DailyPuzzle.PuzzleDate
            })
            .SingleOrDefaultAsync(ct);

        if (score is not null)
        {
            readCache.RefreshLeaderboardOnce(score.GameId, score.PuzzleDate);

            return Results.Ok(new DailyStatusResponse(
                GameId: score.GameId,
                DailyPuzzleId: score.DailyPuzzleId,
                Status: "verified",
                ServerElapsedSeconds: score.ServerElapsedSeconds,
                VerifiedAtUtc: score.VerifiedAtUtc));
        }

        var attempt = await db.DailyAttempts
            .AsNoTracking()
            .Where(a => a.UserOid == currentUser.Oid && a.SubmittedGameId == gameId)
            .OrderByDescending(a => a.StartedAtUtc)
            .Select(a => new
            {
                a.DailyPuzzleId,
                a.RejectedAtUtc
            })
            .FirstOrDefaultAsync(ct);

        if (attempt is not null)
        {
            var existingScore = await db.DailyScores
                .AsNoTracking()
                .Where(s => s.DailyPuzzleId == attempt.DailyPuzzleId && s.UserOid == currentUser.Oid)
                .Select(s => new
                {
                    s.GameId,
                    s.ServerElapsedSeconds,
                    s.VerifiedAtUtc,
                    s.DailyPuzzle.PuzzleDate
                })
                .SingleOrDefaultAsync(ct);

            // Another game of this player was scored first, so this one will never get a score of its own.
            if (existingScore is not null)
            {
                readCache.RefreshLeaderboardOnce(existingScore.GameId, existingScore.PuzzleDate);

                return Results.Ok(new DailyStatusResponse(
                    GameId: gameId,
                    DailyPuzzleId: attempt.DailyPuzzleId,
                    Status: "verified",
                    ServerElapsedSeconds: existingScore.ServerElapsedSeconds,
                    VerifiedAtUtc: existingScore.VerifiedAtUtc));
            }

            string status = attempt.RejectedAtUtc is not null ? "rejected" : "pending";
            return Results.Ok(new DailyStatusResponse(
                GameId: gameId,
                DailyPuzzleId: attempt.DailyPuzzleId,
                Status: status,
                ServerElapsedSeconds: null,
                VerifiedAtUtc: null));
        }

        return Results.NotFound();
    }

    private static Dictionary<string, string[]> ValidateSubmitRequest(DailySubmitRequest request)
    {
        var errors = new Dictionary<string, string[]>();

        if (request.GameId == Guid.Empty)
        {
            errors["gameId"] = ["GameId must be a non-empty GUID."];
        }

        if (request.DailyPuzzleId == Guid.Empty)
        {
            errors["dailyPuzzleId"] = ["DailyPuzzleId must be a non-empty GUID."];
        }

        if (request.ClientSeconds < 0 || request.ClientSeconds > DailyConstants.MaxClientSeconds)
        {
            errors["clientSeconds"] = [$"ClientSeconds must be between 0 and {DailyConstants.MaxClientSeconds}."];
        }

        if (!IsValidSolvedGridFormat(request.SubmittedGrid))
        {
            errors["submittedGrid"] = ["SubmittedGrid must be exactly 81 digits ('1'-'9')."];
        }

        return errors;
    }

    private static bool IsValidSolvedGridFormat(string? grid)
    {
        if (grid is null || grid.Length != DailyConstants.GridLength)
        {
            return false;
        }

        for (int i = 0; i < grid.Length; i++)
        {
            char ch = grid[i];
            if (ch < '1' || ch > '9')
            {
                return false;
            }
        }

        return true;
    }

    private static DateTime TruncateToSeconds(DateTime utc) =>
        new(utc.Ticks - (utc.Ticks % TimeSpan.TicksPerSecond), DateTimeKind.Utc);
}
