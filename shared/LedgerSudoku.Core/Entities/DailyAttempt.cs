namespace LedgerSudoku.Core.Entities;

public sealed class DailyAttempt
{
    public Guid DailyPuzzleId { get; set; }
    public required string UserOid { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public Guid? SubmittedGameId { get; set; }
    public DateTime? RejectedAtUtc { get; set; }

    public DailyPuzzle DailyPuzzle { get; set; } = null!;
    public User User { get; set; } = null!;
}
