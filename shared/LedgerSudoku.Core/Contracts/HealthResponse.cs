namespace LedgerSudoku.Core.Contracts;

public sealed record HealthResponse(
    string Status,
    string Version,
    string Commit,
    string Environment);

public sealed record ReadinessResponse(
    string Status,
    IReadOnlyDictionary<string, string> Checks);
