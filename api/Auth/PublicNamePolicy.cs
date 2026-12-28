namespace LedgerSudoku.Api.Auth;

// Stored names can come from a token that arrived while token names were still allowed.
// When they are not, every reader shows the generated name instead.
public sealed record PublicNamePolicy(bool UseStoredNames);
