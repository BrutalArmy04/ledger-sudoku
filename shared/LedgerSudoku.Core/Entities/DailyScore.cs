namespace LedgerSudoku.Core.Entities;

public sealed class DailyScore
{
    public Guid Id { get; set; }
    public Guid GameId { get; set; }
    public Guid DailyPuzzleId { get; set; }
    public required string UserOid { get; set; }
    public int ServerElapsedSeconds { get; set; }
    public int ClientSeconds { get; set; }
    public DateTime SubmittedAtUtc { get; set; }
    public DateTime VerifiedAtUtc { get; set; }

    public DailyPuzzle DailyPuzzle { get; set; } = null!;
    public User User { get; set; } = null!;
}
