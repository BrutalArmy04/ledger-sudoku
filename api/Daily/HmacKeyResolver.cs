using System.Security.Cryptography;
using LedgerSudoku.Core.Daily;

namespace LedgerSudoku.Api.Daily;

public static class HmacKeyResolver
{
    public const string SigningKeyConfigKey = "Hmac:SigningKey";

    public static (byte[] Key, bool IsEphemeral) Resolve(
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(environment);

        string? configured = configuration[SigningKeyConfigKey];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            byte[] key;
            try
            {
                key = Convert.FromBase64String(configured.Trim());
            }
            catch (FormatException ex)
            {
                throw new InvalidOperationException(
                    $"'{SigningKeyConfigKey}' must be a valid Base64 string.",
                    ex);
            }

            if (key.Length < HmacTokenService.MinimumKeyLengthBytes)
            {
                throw new InvalidOperationException(
                    $"'{SigningKeyConfigKey}' must decode to at least {HmacTokenService.MinimumKeyLengthBytes} bytes (got {key.Length}).");
            }

            return (key, false);
        }

        if (environment.IsDevelopment())
        {
            byte[] ephemeral = RandomNumberGenerator.GetBytes(HmacTokenService.MinimumKeyLengthBytes);
            return (ephemeral, true);
        }

        throw new InvalidOperationException(
            $"'{SigningKeyConfigKey}' is required outside Development (current environment: '{environment.EnvironmentName}').");
    }
}
