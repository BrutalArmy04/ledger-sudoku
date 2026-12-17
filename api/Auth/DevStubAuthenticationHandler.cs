using System.Security.Claims;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Authentication;
using Microsoft.Extensions.Options;

namespace LedgerSudoku.Api.Auth;

public sealed class DevStubAuthenticationHandler(
    IOptionsMonitor<AuthenticationSchemeOptions> options,
    ILoggerFactory logger,
    UrlEncoder encoder)
    : AuthenticationHandler<AuthenticationSchemeOptions>(options, logger, encoder)
{
    public const string SchemeName = "DevStub";
    private const string BearerPrefix = "Bearer ";
    private const string DevTokenPrefix = "dev:";
    private const int MaxOidLength = 64;
    private const int MaxDisplayNameLength = 100;

    protected override Task<AuthenticateResult> HandleAuthenticateAsync()
    {
        if (!Request.Headers.TryGetValue("Authorization", out var headerValues) || headerValues.Count == 0)
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (headerValues.Count > 1)
        {
            return Task.FromResult(AuthenticateResult.Fail("Multiple Authorization headers are not allowed."));
        }

        var header = headerValues[0];
        if (string.IsNullOrWhiteSpace(header))
        {
            return Task.FromResult(AuthenticateResult.NoResult());
        }

        if (!header.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(AuthenticateResult.Fail("Authorization header must use the Bearer scheme."));
        }

        var token = header[BearerPrefix.Length..].Trim();
        if (!token.StartsWith(DevTokenPrefix, StringComparison.Ordinal))
        {
            return Task.FromResult(AuthenticateResult.Fail("DevStub token must start with 'dev:'."));
        }

        var payload = token[DevTokenPrefix.Length..];
        var separatorIndex = payload.IndexOf(':');
        if (separatorIndex <= 0)
        {
            return Task.FromResult(AuthenticateResult.Fail("DevStub token must be formatted as 'dev:<oid>:<displayName>'."));
        }

        var oid = payload[..separatorIndex];
        var displayName = payload[(separatorIndex + 1)..].Trim();

        if (string.IsNullOrWhiteSpace(oid) || oid.Any(char.IsWhiteSpace) || oid.Length > MaxOidLength)
        {
            return Task.FromResult(AuthenticateResult.Fail("DevStub token contains an invalid oid."));
        }

        if (string.IsNullOrWhiteSpace(displayName) || displayName.Length > MaxDisplayNameLength)
        {
            return Task.FromResult(AuthenticateResult.Fail("DevStub token contains an invalid displayName."));
        }

        var claims = new[]
        {
            new Claim(LedgerClaimTypes.Oid, oid),
            new Claim(LedgerClaimTypes.Name, displayName)
        };

        var identity = new ClaimsIdentity(claims, SchemeName, LedgerClaimTypes.Name, ClaimTypes.Role);
        var principal = new ClaimsPrincipal(identity);
        var ticket = new AuthenticationTicket(principal, SchemeName);

        return Task.FromResult(AuthenticateResult.Success(ticket));
    }

    protected override Task HandleChallengeAsync(AuthenticationProperties properties)
    {
        Response.Headers.WWWAuthenticate = "Bearer";
        return base.HandleChallengeAsync(properties);
    }
}
