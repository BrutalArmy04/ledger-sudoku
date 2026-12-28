using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;

namespace LedgerSudoku.Api.Auth;

internal static class EntraAuthentication
{
    private const string TenantIdClaim = "tid";
    private const string ScopeClaim = "scp";
    private static readonly string[] ClaimsInUse = [LedgerClaimTypes.Oid, TenantIdClaim, ScopeClaim];
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(2);

    public static void AddEntraAuthentication(this IServiceCollection services, EntraAuthSettings settings)
    {
        services
            .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // The issuer and the signing keys come from this authority's published metadata.
                options.Authority = settings.Authority;
                options.Audience = settings.Audience;
                options.MapInboundClaims = false;
                options.TokenValidationParameters.NameClaimType = LedgerClaimTypes.Name;
                options.TokenValidationParameters.ValidAlgorithms = [SecurityAlgorithms.RsaSha256];
                options.TokenValidationParameters.ClockSkew = ClockSkew;
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        ValidateIdentity(context, settings);
                        return Task.CompletedTask;
                    }
                };
            });

        services.Configure<AuthorizationOptions>(options =>
            options.DefaultPolicy = new AuthorizationPolicyBuilder(JwtBearerDefaults.AuthenticationScheme)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => HasScope(context.User, settings.RequiredScope))
                .Build());
    }

    private static void ValidateIdentity(TokenValidatedContext context, EntraAuthSettings settings)
    {
        var identity = context.Principal?.Identity as ClaimsIdentity;
        if (!string.Equals(identity?.FindFirst(TenantIdClaim)?.Value, settings.TenantId, StringComparison.OrdinalIgnoreCase))
        {
            Reject(context, "The 'tid' claim is missing or names another tenant.");
            return;
        }

        Claim? oid = identity!.FindFirst(LedgerClaimTypes.Oid);
        if (!Guid.TryParseExact(oid?.Value, "D", out Guid userId) || userId == Guid.Empty)
        {
            Reject(context, "The 'oid' claim is missing or is not a GUID.");
            return;
        }

        // One spelling per user, because ids are also compared outside SQL.
        identity.RemoveClaim(oid);
        identity.AddClaim(new Claim(LedgerClaimTypes.Oid, userId.ToString("D")));

        KeepOnlyClaimsInUse(identity, settings.UseTokenName);
    }

    // The rest of the API never sees a name that it may not publish, nor the email address.
    private static void KeepOnlyClaimsInUse(ClaimsIdentity identity, bool useTokenName)
    {
        foreach (Claim claim in identity.Claims.ToList())
        {
            bool isUsed = ClaimsInUse.Contains(claim.Type)
                || (useTokenName && claim.Type == LedgerClaimTypes.Name);
            if (!isUsed)
            {
                identity.RemoveClaim(claim);
            }
        }
    }

    // The signature was already valid, so this points to a tenant or app registration mistake.
    private static void Reject(TokenValidatedContext context, string reason)
    {
        context.HttpContext.RequestServices.GetRequiredService<ILoggerFactory>()
            .CreateLogger(typeof(EntraAuthentication).FullName!)
            .LogWarning("Rejected a signed access token. {Reason}", reason);
        context.Fail(reason);
    }

    private static bool HasScope(ClaimsPrincipal user, string requiredScope) =>
        user.FindFirstValue(ScopeClaim)?.Split(' ').Contains(requiredScope, StringComparer.Ordinal) == true;
}
