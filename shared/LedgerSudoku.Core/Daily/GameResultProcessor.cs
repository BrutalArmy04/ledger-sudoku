using System.Text.Json;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Core.Daily;

public enum ProcessOutcome
{
    Accepted,
    Duplicate,
    DeadLetter
}

public sealed record ProcessResult(ProcessOutcome Outcome, string? Reason = null);

public sealed class GameResultProcessor
{
    private readonly AppDbContext _db;
    private readonly TimeProvider _timeProvider;

    public GameResultProcessor(AppDbContext db, TimeProvider? timeProvider = null)
    {
        _db = db ?? throw new ArgumentNullException(nameof(db));
        _timeProvider = timeProvider ?? TimeProvider.System;
    }

    public async Task<ProcessResult> ProcessAsync(string body, CancellationToken ct = default)
    {
        DateTimeOffset now = _timeProvider.GetUtcNow();
        DateTime nowUtc = now.UtcDateTime;

        // (a) Parse & basic schema/id checks
        if (string.IsNullOrWhiteSpace(body))
        {
            return new ProcessResult(ProcessOutcome.DeadLetter, "invalid-json");
        }

        GameResultMessage? msg;
        try
        {
            msg = JsonSerializer.Deserialize<GameResultMessage>(body, GameResultMessage.JsonOptions);
        }
        catch (JsonException)
        {
            return new ProcessResult(ProcessOutcome.DeadLetter, "invalid-json");
        }

        if (msg is null)
        {
            return new ProcessResult(ProcessOutcome.DeadLetter, "invalid-json");
        }

        if (msg.SchemaVersion != GameResultMessage.CurrentSchemaVersion)
        {
            return await DeadLetterAsync("unsupported-schema-version", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        if (msg.GameId == Guid.Empty
            || msg.DailyPuzzleId == Guid.Empty
            || string.IsNullOrWhiteSpace(msg.UserOid))
        {
            return await DeadLetterAsync("invalid-ids", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (b) Puzzle exists + grid format (81 x '1'-'9')
        DailyPuzzle? puzzle = await _db.DailyPuzzles
            .AsNoTracking()
            .SingleOrDefaultAsync(p => p.Id == msg.DailyPuzzleId, ct)
            .ConfigureAwait(false);

        if (puzzle is null)
        {
            return await DeadLetterAsync("unknown-puzzle", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        if (!IsValidSolvedGridFormat(msg.SubmittedGrid))
        {
            return await DeadLetterAsync("bad-grid", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (c) Same puzzle and user = duplicate; any other GameId match = collision
        ProcessResult? existing = await CheckExistingScoreAsync(msg, nowUtc, ct).ConfigureAwait(false);
        if (existing is not null)
        {
            return existing;
        }

        // (d) Attempt exists + start timestamp matches
        DailyAttempt? attempt = await _db.DailyAttempts
            .AsNoTracking()
            .SingleOrDefaultAsync(
                a => a.DailyPuzzleId == msg.DailyPuzzleId && a.UserOid == msg.UserOid,
                ct)
            .ConfigureAwait(false);

        if (attempt is null)
        {
            return await DeadLetterAsync("no-attempt", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        if (msg.StartedAtUtc != attempt.StartedAtUtc)
        {
            return await DeadLetterAsync("start-mismatch", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (e) Givens intact + exact solution match
        for (int i = 0; i < DailyConstants.GridLength; i++)
        {
            char clue = puzzle.Clues[i];
            if (clue != '0' && msg.SubmittedGrid[i] != clue)
            {
                return await DeadLetterAsync("givens-tampered", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                    .ConfigureAwait(false);
            }
        }

        if (!string.Equals(msg.SubmittedGrid, puzzle.Solution, StringComparison.Ordinal))
        {
            return await DeadLetterAsync("wrong-solution", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (f) Timing bounds
        if (msg.ServerElapsedSeconds < 0
            || msg.ServerElapsedSeconds > DailyConstants.MaxServerElapsedSeconds
            || msg.ClientSeconds < 0
            || msg.ClientSeconds > DailyConstants.MaxClientSeconds
            || msg.SubmittedAtUtc < attempt.StartedAtUtc)
        {
            return await DeadLetterAsync("bad-timing", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (g) Collision with an existing non-daily Game row
        bool gameExists = await _db.Games
            .AsNoTracking()
            .AnyAsync(g => g.Id == msg.GameId, ct)
            .ConfigureAwait(false);

        if (gameExists)
        {
            return await DeadLetterAsync("game-id-collision", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
        }

        // (h) Insert DailyScore + Game in a single SaveChanges (one transaction)
        var score = new DailyScore
        {
            Id = Guid.CreateVersion7(now),
            GameId = msg.GameId,
            DailyPuzzleId = msg.DailyPuzzleId,
            UserOid = msg.UserOid,
            ServerElapsedSeconds = msg.ServerElapsedSeconds,
            ClientSeconds = msg.ClientSeconds,
            SubmittedAtUtc = msg.SubmittedAtUtc,
            VerifiedAtUtc = nowUtc
        };

        var game = new Game
        {
            Id = msg.GameId,
            UserOid = msg.UserOid,
            Difficulty = puzzle.Difficulty,
            Result = GameConstants.ResultWon,
            StartedAtUtc = attempt.StartedAtUtc,
            FinishedAtUtc = msg.SubmittedAtUtc,
            Seconds = msg.ServerElapsedSeconds,
            Mistakes = 0,
            HintsUsed = 0,
            DailyPuzzleId = msg.DailyPuzzleId,
            ReceivedAtUtc = nowUtc
        };

        _db.DailyScores.Add(score);
        _db.Games.Add(game);

        try
        {
            await _db.SaveChangesAsync(ct).ConfigureAwait(false);
            return new ProcessResult(ProcessOutcome.Accepted);
        }
        catch (DbUpdateException ex) when (SqlExceptionHelper.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();

            ProcessResult? existingNow = await CheckExistingScoreAsync(msg, nowUtc, ct).ConfigureAwait(false);
            if (existingNow is not null)
            {
                return existingNow;
            }

            bool gameNowExists = await _db.Games
                .AsNoTracking()
                .AnyAsync(g => g.Id == msg.GameId, ct)
                .ConfigureAwait(false);

            if (gameNowExists)
            {
                return await DeadLetterAsync("game-id-collision", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                    .ConfigureAwait(false);
            }

            throw;
        }
    }

    // Duplicate only for this player's own score on this puzzle. Any other score that already uses
    // the GameId is a collision. Returns null when neither exists.
    private async Task<ProcessResult?> CheckExistingScoreAsync(
        GameResultMessage msg,
        DateTime nowUtc,
        CancellationToken ct)
    {
        List<bool> isOwnScore = await _db.DailyScores
            .AsNoTracking()
            .Where(s => s.GameId == msg.GameId
                || (s.DailyPuzzleId == msg.DailyPuzzleId && s.UserOid == msg.UserOid))
            .Select(s => s.DailyPuzzleId == msg.DailyPuzzleId && s.UserOid == msg.UserOid)
            .ToListAsync(ct)
            .ConfigureAwait(false);

        if (isOwnScore.Count == 0)
        {
            return null;
        }

        return isOwnScore.Contains(true)
            ? new ProcessResult(ProcessOutcome.Duplicate)
            : await DeadLetterAsync("game-id-collision", msg.DailyPuzzleId, msg.UserOid, msg.GameId, nowUtc, ct)
                .ConfigureAwait(false);
    }

    private async Task<ProcessResult> DeadLetterAsync(
        string reason,
        Guid dailyPuzzleId,
        string? userOid,
        Guid gameId,
        DateTime nowUtc,
        CancellationToken ct)
    {
        if (dailyPuzzleId != Guid.Empty && !string.IsNullOrWhiteSpace(userOid) && gameId != Guid.Empty)
        {
            try
            {
                await _db.DailyAttempts
                    .Where(a => a.DailyPuzzleId == dailyPuzzleId
                        && a.UserOid == userOid
                        && a.SubmittedGameId == gameId)
                    .ExecuteUpdateAsync(
                        setters => setters.SetProperty(a => a.RejectedAtUtc, nowUtc),
                        ct)
                    .ConfigureAwait(false);
            }
            catch (Exception) when (!ct.IsCancellationRequested)
            {
                // Best effort: never let rejection tracking fail past the DeadLetter outcome.
            }
        }

        return new ProcessResult(ProcessOutcome.DeadLetter, reason);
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
}
