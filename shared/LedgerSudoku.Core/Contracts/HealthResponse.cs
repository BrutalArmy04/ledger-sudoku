namespace LedgerSudoku.Core.Contracts;

public sealed record HealthResponse(
    string Status,
    string Version,
    string Commit,
    string Environment);
