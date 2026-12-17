namespace LedgerSudoku.Core.Entities;

public sealed class Game
{
    public Guid Id { get; set; }
    public required string UserOid { get; set; }
    public required string Difficulty { get; set; }
    public required string Result { get; set; }
    public DateTime StartedAtUtc { get; set; }
    public DateTime FinishedAtUtc { get; set; }
    public int Seconds { get; set; }
    public int Mistakes { get; set; }
    public int HintsUsed { get; set; }
    public Guid? DailyPuzzleId { get; set; }
    public DateTime ReceivedAtUtc { get; set; }

    public User User { get; set; } = null!;
    public DailyPuzzle? DailyPuzzle { get; set; }
}
