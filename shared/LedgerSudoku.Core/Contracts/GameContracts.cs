namespace LedgerSudoku.Core.Contracts;

public sealed record CreateGameRequest(
    Guid Id,
    string Difficulty,
    string Result,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset FinishedAtUtc,
    int Seconds,
    int Mistakes,
    int HintsUsed,
    Guid? DailyPuzzleId = null);

public sealed record CreateGameResponse(
    Guid Id,
    string Status);

public sealed record GameDto(
    Guid Id,
    string Difficulty,
    string Result,
    DateTime StartedAtUtc,
    DateTime FinishedAtUtc,
    int Seconds,
    int Mistakes,
    int HintsUsed,
    Guid? DailyPuzzleId,
    DateTime ReceivedAtUtc);

public sealed record PagedGamesResponse(
    IReadOnlyList<GameDto> Items,
    int Total,
    int Limit,
    int Offset);

public sealed record GameStatsResponse(
    int GamesPlayed,
    int GamesWon,
    int CurrentStreak,
    int BestStreak,
    IReadOnlyDictionary<string, int> BestTimes,
    IReadOnlyDictionary<string, int> Completions);
