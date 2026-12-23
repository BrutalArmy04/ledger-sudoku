using LedgerSudoku.Api.Auth;
using LedgerSudoku.Api.Caching;
using LedgerSudoku.Core.Data;
using LedgerSudoku.Core.Users;
using Microsoft.EntityFrameworkCore;

namespace LedgerSudoku.Api.Daily;

public sealed record DailyMetadata(Guid Id, DateOnly PuzzleDate, string Difficulty, int ClueCount);

public sealed record LeaderboardRow(string DisplayName, int ElapsedSeconds, DateTime SubmittedAtUtc);

public sealed record LeaderboardSnapshot(
    Guid DailyPuzzleId,
    DateOnly PuzzleDate,
    string Difficulty,
    int TotalEntries,
    IReadOnlyList<LeaderboardRow> TopRows);

// Per-replica cache for the anonymous daily reads. It must never hold user-specific data.
public sealed class DailyReadCache
{
    public const int MaxCachedDates = 100;
    public const int MaxRememberedGames = 1000;
    public static readonly TimeSpan LeaderboardLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan NotGeneratedYetLifetime = TimeSpan.FromSeconds(5);

    // Longer than the full SQL retry sequence (about 71 s of waits).
    private static readonly TimeSpan LoadTimeout = TimeSpan.FromMinutes(2);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly TimeProvider _timeProvider;
    private readonly PublicNamePolicy _names;
    private readonly SingleFlightCache<DateOnly, DailyMetadata?> _daily;
    private readonly SingleFlightCache<DateOnly, LeaderboardSnapshot?> _leaderboards;

    private readonly object _refreshGate = new();
    private readonly HashSet<Guid> _refreshedGames = [];
    private readonly Queue<Guid> _refreshedGamesOrder = new();

    public DailyReadCache(
        IServiceScopeFactory scopeFactory,
        TimeProvider timeProvider,
        PublicNamePolicy names,
        IHostApplicationLifetime lifetime)
    {
        ArgumentNullException.ThrowIfNull(lifetime);
        _scopeFactory = scopeFactory ?? throw new ArgumentNullException(nameof(scopeFactory));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _names = names ?? throw new ArgumentNullException(nameof(names));
        _daily = new(timeProvider, MaxCachedDates, LoadTimeout, lifetime.ApplicationStopping);
        _leaderboards = new(timeProvider, MaxCachedDates, LoadTimeout, lifetime.ApplicationStopping);
    }

    public Task<DailyMetadata?> GetDailyAsync(DateOnly date, CancellationToken ct) =>
        _daily.GetOrLoadAsync(date, token => LoadDailyAsync(date, token), ct);

    public Task<LeaderboardSnapshot?> GetLeaderboardAsync(DateOnly date, CancellationToken ct) =>
        _leaderboards.GetOrLoadAsync(date, token => LoadLeaderboardAsync(date, token), ct);

    // The caller has read the verified score from SQL, so the next load includes it.
    public void RefreshLeaderboardOnce(Guid gameId, DateOnly puzzleDate)
    {
        lock (_refreshGate)
        {
            if (!_refreshedGames.Add(gameId))
            {
                return;
            }

            _refreshedGamesOrder.Enqueue(gameId);
            if (_refreshedGamesOrder.Count > MaxRememberedGames)
            {
                _refreshedGames.Remove(_refreshedGamesOrder.Dequeue());
            }

            _leaderboards.Remove(puzzleDate);
        }
    }

    private async Task<CacheResult<DailyMetadata?>> LoadDailyAsync(DateOnly date, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        DailyMetadata? puzzle = await db.DailyPuzzles
            .AsNoTracking()
            .Where(p => p.PuzzleDate == date)
            .Select(p => new DailyMetadata(p.Id, p.PuzzleDate, p.Difficulty, p.ClueCount))
            .SingleOrDefaultAsync(ct);

        DateTimeOffset expiresAtUtc = puzzle is null
            ? _timeProvider.GetUtcNow() + NotGeneratedYetLifetime
            : new DateTimeOffset(date.AddDays(1), TimeOnly.MinValue, TimeSpan.Zero);

        return new(puzzle, expiresAtUtc);
    }

    private async Task<CacheResult<LeaderboardSnapshot?>> LoadLeaderboardAsync(DateOnly date, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopeFactory.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        var puzzle = await db.DailyPuzzles
            .AsNoTracking()
            .Where(p => p.PuzzleDate == date)
            .Select(p => new { p.Id, p.PuzzleDate, p.Difficulty })
            .SingleOrDefaultAsync(ct);

        if (puzzle is null)
        {
            DateTimeOffset now = _timeProvider.GetUtcNow();
            bool mayStillBeGenerated = date >= DateOnly.FromDateTime(now.UtcDateTime);
            return new(null, now + (mayStillBeGenerated ? NotGeneratedYetLifetime : LeaderboardLifetime));
        }

        int totalEntries = await db.DailyScores
            .AsNoTracking()
            .CountAsync(s => s.DailyPuzzleId == puzzle.Id, ct);

        var scores = await db.DailyScores
            .AsNoTracking()
            .Where(s => s.DailyPuzzleId == puzzle.Id)
            .OrderBy(s => s.ServerElapsedSeconds)
            .ThenBy(s => s.SubmittedAtUtc)
            .ThenBy(s => s.Id)
            .Take(LeaderboardEndpoints.MaxLimit)
            .Select(s => new { s.UserOid, s.User.DisplayName, s.ServerElapsedSeconds, s.SubmittedAtUtc })
            .ToListAsync(ct);

        // Checked again on read, so a name stored before the current rules cannot be published.
        List<LeaderboardRow> rows = scores.ConvertAll(s => new LeaderboardRow(
            PublicDisplayName.From(_names.UseStoredNames ? s.DisplayName : null, s.UserOid),
            s.ServerElapsedSeconds,
            s.SubmittedAtUtc));

        return new(
            new LeaderboardSnapshot(puzzle.Id, puzzle.PuzzleDate, puzzle.Difficulty, totalEntries, rows),
            _timeProvider.GetUtcNow() + LeaderboardLifetime);
    }
}
