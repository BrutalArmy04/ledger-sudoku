namespace LedgerSudoku.Api.Cors;

public static class CorsRegistration
{
    public const string AllowedOriginsConfigKey = "Cors:AllowedOrigins";
    public const string PolicyName = "LedgerClient";

    public static bool AddLedgerCors(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        string[]? origins = configuration.GetSection(AllowedOriginsConfigKey).Get<string[]>();
        if (origins is null || origins.Length == 0)
        {
            return false;
        }

        for (int i = 0; i < origins.Length; i++)
        {
            ValidateOrigin(origins[i]);
        }

        services.AddCors(options =>
        {
            options.AddPolicy(PolicyName, policy =>
            {
                policy
                    .WithOrigins(origins)
                    .WithMethods("GET", "POST")
                    .WithHeaders("Authorization", "Content-Type");
            });
        });

        return true;
    }

    private static void ValidateOrigin(string? origin)
    {
        if (string.IsNullOrWhiteSpace(origin)
            || !string.Equals(origin, origin.Trim(), StringComparison.Ordinal)
            || origin.EndsWith('/')
            || origin.Contains('?')
            || origin.Contains('#')
            || !Uri.TryCreate(origin, UriKind.Absolute, out Uri? uri)
            || (!string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            || string.IsNullOrEmpty(uri.Host)
            || !string.IsNullOrEmpty(uri.UserInfo)
            || !string.Equals(uri.AbsolutePath, "/", StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"'{AllowedOriginsConfigKey}' contains an invalid origin '{origin ?? "<null>"}'. " +
                "Each origin must be an absolute http/https URI without a path or trailing slash.");
        }
    }
}
