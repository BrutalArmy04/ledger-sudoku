namespace LedgerSudoku.Core.Data;

public static class DailyConstants
{
    public const int GridLength = 81;
    public const int MinClueCount = 17;
    public const int MaxClueCount = 81;
    public const int MaxBlobArchivePathLength = 256;

    public const int MaxServerElapsedSeconds = 86_400; // 24 hours
    public const int MaxClientSeconds = GameConstants.MaxSeconds; // 7 days

    public const string DailyPuzzlesPrimaryKeyName = "PK_DailyPuzzles";
    public const string DailyPuzzlesDateUniqueIndexName = "UX_DailyPuzzles_PuzzleDate";
    public const string DailyAttemptsPrimaryKeyName = "PK_DailyAttempts";
    public const string DailyScoresPrimaryKeyName = "PK_DailyScores";
    public const string DailyScoresGameIdUniqueIndexName = "UX_DailyScores_GameId";
    public const string DailyScoresPuzzleUserUniqueIndexName = "UX_DailyScores_DailyPuzzleId_UserOid";
    public const string DailyScoresLeaderboardIndexName = "IX_DailyScores_Leaderboard";
    public const string GamesDailyPuzzleForeignKeyName = "FK_Games_DailyPuzzles_DailyPuzzleId";
}
