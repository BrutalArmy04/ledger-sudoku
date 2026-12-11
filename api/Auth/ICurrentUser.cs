namespace LedgerSudoku.Api.Auth;

public interface ICurrentUser
{
    bool IsAuthenticated { get; }
    string Oid { get; }
    string DisplayName { get; }
}
