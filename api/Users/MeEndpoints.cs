using LedgerSudoku.Api.Auth;
using LedgerSudoku.Core.Contracts;

namespace LedgerSudoku.Api.Users;

public static class MeEndpoints
{
    public static IEndpointRouteBuilder MapMeEndpoints(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapGet("/api/me", GetMe).RequireAuthorization();
        return endpoints;
    }

    // The name comes from the token, so this never wakes a paused database.
    private static IResult GetMe(ICurrentUser currentUser, HttpContext context)
    {
        context.Response.Headers.CacheControl = "no-store";
        return Results.Ok(new MeResponse(currentUser.DisplayName));
    }
}
