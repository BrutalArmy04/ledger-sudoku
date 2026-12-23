using Microsoft.AspNetCore.Authentication;

namespace LedgerSudoku.Api.Auth;

public static class AuthExtensions
{
    public const string DevStubMode = "DevStub";
    public const string EntraMode = "Entra";

    public static IServiceCollection AddLedgerAuthentication(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        var mode = configuration["Auth:Mode"];

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, HttpContextCurrentUser>();

        if (string.Equals(mode, DevStubMode, StringComparison.OrdinalIgnoreCase))
        {
            if (!environment.IsDevelopment())
            {
                throw new InvalidOperationException(
                    $"Auth:Mode '{DevStubMode}' is only permitted in the Development environment (current: '{environment.EnvironmentName}').");
            }

            services.AddSingleton(new PublicNamePolicy(UseStoredNames: true));
            services
                .AddAuthentication(options =>
                {
                    options.DefaultAuthenticateScheme = DevStubAuthenticationHandler.SchemeName;
                    options.DefaultChallengeScheme = DevStubAuthenticationHandler.SchemeName;
                })
                .AddScheme<AuthenticationSchemeOptions, DevStubAuthenticationHandler>(
                    DevStubAuthenticationHandler.SchemeName,
                    _ => { });
        }
        else if (string.Equals(mode, EntraMode, StringComparison.OrdinalIgnoreCase))
        {
            EntraAuthSettings settings = EntraAuthSettings.Read(configuration);
            services.AddSingleton(new PublicNamePolicy(settings.UseTokenName));
            services.AddEntraAuthentication(settings);
        }
        else
        {
            throw new InvalidOperationException(
                $"Unsupported or missing Auth:Mode '{mode ?? "<null>"}'. Expected '{DevStubMode}' (Development only) or '{EntraMode}'.");
        }

        services.AddAuthorization();

        return services;
    }
}
