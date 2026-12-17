using LedgerSudoku.Core.Contracts;
using LedgerSudoku.Core.Data;

namespace LedgerSudoku.Core.Stats;

public sealed record GameStatEntry(
    Guid Id,
    string Difficulty,
    string Result,
    int Seconds,
    DateTime StartedAtUtc,
    DateTime FinishedAtUtc,
    Guid? DailyPuzzleId);

public static class GameStatsCalculator
{
    public static GameStatsResponse Compute(IEnumerable<GameStatEntry> games)
    {
        var classicOrdered = games
            .Where(g => g.DailyPuzzleId is null)
            .OrderBy(g => g.FinishedAtUtc)
            .ThenBy(g => g.StartedAtUtc)
            .ThenBy(g => g.Id);

        var gamesPlayed = 0;
        var gamesWon = 0;
        var currentStreak = 0;
        var bestStreak = 0;
        var bestTimes = new Dictionary<string, int>(StringComparer.Ordinal);
        var completions = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var game in classicOrdered)
        {
            gamesPlayed++;

            if (string.Equals(game.Result, GameConstants.ResultWon, StringComparison.Ordinal))
            {
                gamesWon++;
                currentStreak++;
                if (currentStreak > bestStreak)
                {
                    bestStreak = currentStreak;
                }

                if (!bestTimes.TryGetValue(game.Difficulty, out var currentBest) || game.Seconds < currentBest)
                {
                    bestTimes[game.Difficulty] = game.Seconds;
                }

                completions[game.Difficulty] = completions.GetValueOrDefault(game.Difficulty) + 1;
            }
            else if (string.Equals(game.Result, GameConstants.ResultAbandoned, StringComparison.Ordinal))
            {
                currentStreak = 0;
            }
        }

        return new GameStatsResponse(
            GamesPlayed: gamesPlayed,
            GamesWon: gamesWon,
            CurrentStreak: currentStreak,
            BestStreak: bestStreak,
            BestTimes: bestTimes,
            Completions: completions);
    }
}
