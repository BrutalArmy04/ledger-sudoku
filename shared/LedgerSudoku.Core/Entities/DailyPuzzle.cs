namespace LedgerSudoku.Core.Entities;

public sealed class DailyPuzzle
{
    public Guid Id { get; set; }
    public DateOnly PuzzleDate { get; set; }
    public required string Difficulty { get; set; }
    public required string Clues { get; set; }
    public required string Solution { get; set; }
    public int ClueCount { get; set; }
    public required string BlobArchivePath { get; set; }
    public DateTime CreatedAtUtc { get; set; }

    public ICollection<Game> Games { get; set; } = [];
    public ICollection<DailyAttempt> Attempts { get; set; } = [];
    public ICollection<DailyScore> Scores { get; set; } = [];
}
