using System.Security.Claims;
using LedgerSudoku.Core.Users;

namespace LedgerSudoku.Api.Auth;

public sealed class HttpContextCurrentUser(IHttpContextAccessor httpContextAccessor) : ICurrentUser
{
    private ClaimsPrincipal? Principal => httpContextAccessor.HttpContext?.User;

    public bool IsAuthenticated => TryGetOid() is not null;

    public string Oid =>
        TryGetOid() ?? throw new InvalidOperationException(
            "Current user is not authenticated or does not have an 'oid' claim.");

    public string DisplayName
    {
        get
        {
            var oid = Oid;
            string? name = Principal?.FindFirstValue(LedgerClaimTypes.Name)
                ?? Principal?.FindFirstValue(ClaimTypes.Name);
            return PublicDisplayName.From(name, oid);
        }
    }

    private string? TryGetOid()
    {
        if (Principal?.Identity?.IsAuthenticated != true)
        {
            return null;
        }

        var oid = Principal.FindFirstValue(LedgerClaimTypes.Oid)
            ?? Principal.FindFirstValue(LedgerClaimTypes.EntraObjectIdentifier);

        return string.IsNullOrWhiteSpace(oid) ? null : oid;
    }
}
