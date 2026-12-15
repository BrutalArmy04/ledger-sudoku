namespace LedgerSudoku.Core.Entities;

public sealed class User
{
    public required string Oid { get; set; }
    public required string DisplayName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }

    public ICollection<Game> Games { get; set; } = [];
    public ICollection<DailyAttempt> DailyAttempts { get; set; } = [];
    public ICollection<DailyScore> DailyScores { get; set; } = [];
}
