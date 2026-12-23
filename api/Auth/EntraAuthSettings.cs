namespace LedgerSudoku.Api.Auth;

public sealed record EntraAuthSettings(
    string Authority,
    string TenantId,
    string Audience,
    string RequiredScope,
    bool UseTokenName)
{
    public const string AuthorityKey = "Auth:Entra:Authority";
    public const string TenantIdKey = "Auth:Entra:TenantId";
    public const string AudienceKey = "Auth:Entra:Audience";
    public const string RequiredScopeKey = "Auth:Entra:RequiredScope";
    public const string UseTokenNameKey = "Auth:Entra:UseTokenName";

    // Reports every problem at once. It checks the format only: nothing is sent to the tenant at startup.
    public static EntraAuthSettings Read(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);

        var problems = new List<string>();
        string authority = ReadAuthority(configuration, problems);
        string tenantId = ReadGuid(configuration, TenantIdKey, problems);
        string audience = ReadGuid(configuration, AudienceKey, problems);
        string requiredScope = ReadScope(configuration, problems);
        bool useTokenName = ReadUseTokenName(configuration, problems);

        if (problems.Count > 0)
        {
            throw new InvalidOperationException(
                $"Entra authentication is not configured yet. {string.Join(" ", problems)}");
        }

        return new EntraAuthSettings(authority, tenantId, audience, requiredScope, useTokenName);
    }

    private static string ReadAuthority(IConfiguration configuration, List<string> problems)
    {
        string? value = configuration[AuthorityKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            problems.Add($"'{AuthorityKey}' is missing.");
            return string.Empty;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out Uri? uri)
            || uri.Scheme != Uri.UriSchemeHttps
            || uri.UserInfo.Length > 0
            || value.Contains('?')
            || value.Contains('#')
            || value.Any(char.IsWhiteSpace)
            || !value.EndsWith("/v2.0", StringComparison.Ordinal))
        {
            problems.Add($"'{AuthorityKey}' must be an https address that ends in '/v2.0', without a query or fragment.");
        }

        return value;
    }

    private static string ReadGuid(IConfiguration configuration, string key, List<string> problems)
    {
        string? value = configuration[key];
        if (string.IsNullOrWhiteSpace(value))
        {
            problems.Add($"'{key}' is missing.");
            return string.Empty;
        }

        if (!Guid.TryParseExact(value, "D", out Guid id) || id == Guid.Empty)
        {
            problems.Add($"'{key}' must be a non-empty GUID.");
        }

        return id.ToString("D");
    }

    private static string ReadScope(IConfiguration configuration, List<string> problems)
    {
        string? value = configuration[RequiredScopeKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            problems.Add($"'{RequiredScopeKey}' is missing.");
            return string.Empty;
        }

        if (value.Any(char.IsWhiteSpace) || value.Contains('/'))
        {
            problems.Add($"'{RequiredScopeKey}' must be one short scope name, such as 'games.access', not the full 'api://' address.");
        }

        return value;
    }

    // Off unless it is turned on: with personal Microsoft accounts the token carries the player's own name.
    private static bool ReadUseTokenName(IConfiguration configuration, List<string> problems)
    {
        string? value = configuration[UseTokenNameKey];
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        if (!bool.TryParse(value, out bool useTokenName))
        {
            problems.Add($"'{UseTokenNameKey}' must be 'true' or 'false'.");
        }

        return useTokenName;
    }
}
