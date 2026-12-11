namespace LedgerSudoku.Core.Entities;

public sealed class User
{
    public required string Oid { get; set; }
    public required string DisplayName { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public DateTime LastSeenAtUtc { get; set; }

    public ICollection<Game> Games { get; set; } = [];
}
