using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace LedgerSudoku.Core.Daily;

public sealed record DailyTokenPayload(
    [property: JsonPropertyName("v")] int Version,
    [property: JsonPropertyName("pid")] Guid DailyPuzzleId,
    [property: JsonPropertyName("oid")] string UserOid,
    [property: JsonPropertyName("d")] string PuzzleDate,
    [property: JsonPropertyName("iat")] long IssuedAtEpochSeconds,
    [property: JsonPropertyName("exp")] long ExpiresAtEpochSeconds);

public enum TokenStatus
{
    Valid,
    Malformed,
    BadSignature,
    UnsupportedVersion,
    Expired,
    PuzzleMismatch,
    UserMismatch
}

public sealed record TokenCheck(TokenStatus Status, DailyTokenPayload? Payload)
{
    public bool IsValid => Status == TokenStatus.Valid;
}

public sealed class HmacTokenService
{
    public const int CurrentVersion = 1;
    public const int MinimumKeyLengthBytes = 32;
    public static readonly TimeSpan DefaultTokenLifetime = TimeSpan.FromHours(24);

    private static readonly JsonSerializerOptions CompactJsonOptions = new()
    {
        WriteIndented = false
    };

    private readonly byte[] _key;

    public HmacTokenService(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        if (key.Length < MinimumKeyLengthBytes)
        {
            throw new ArgumentException(
                $"HMAC signing key must be at least {MinimumKeyLengthBytes} bytes (got {key.Length}).",
                nameof(key));
        }

        _key = key.ToArray();
    }

    public static HmacTokenService FromBase64(string base64Key)
    {
        if (string.IsNullOrWhiteSpace(base64Key))
        {
            throw new ArgumentException("HMAC signing key cannot be empty.", nameof(base64Key));
        }

        byte[] keyBytes;
        try
        {
            keyBytes = Convert.FromBase64String(base64Key.Trim());
        }
        catch (FormatException ex)
        {
            throw new ArgumentException("HMAC signing key is not valid Base64.", nameof(base64Key), ex);
        }

        return new HmacTokenService(keyBytes);
    }

    public string Create(DailyTokenPayload payload)
    {
        ArgumentNullException.ThrowIfNull(payload);

        byte[] payloadBytes = JsonSerializer.SerializeToUtf8Bytes(payload, CompactJsonOptions);
        byte[] signatureBytes = HMACSHA256.HashData(_key, payloadBytes);

        return $"{Base64Url.EncodeToString(payloadBytes)}.{Base64Url.EncodeToString(signatureBytes)}";
    }

    public TokenCheck Verify(string? token, Guid expectedPid, string expectedOid, DateTime nowUtc)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        int dotIndex = token.IndexOf('.');
        if (dotIndex <= 0 || dotIndex == token.Length - 1 || token.IndexOf('.', dotIndex + 1) >= 0)
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        ReadOnlySpan<char> payloadPart = token.AsSpan(0, dotIndex);
        ReadOnlySpan<char> signaturePart = token.AsSpan(dotIndex + 1);

        if (!Base64Url.IsValid(payloadPart) || !Base64Url.IsValid(signaturePart))
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        byte[] receivedPayloadBytes;
        byte[] receivedSignatureBytes;
        try
        {
            receivedPayloadBytes = Base64Url.DecodeFromChars(payloadPart);
            receivedSignatureBytes = Base64Url.DecodeFromChars(signaturePart);
        }
        catch (FormatException)
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        // Verify signature over the received payload bytes (never re-serialized).
        byte[] expectedSignatureBytes = HMACSHA256.HashData(_key, receivedPayloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(expectedSignatureBytes, receivedSignatureBytes))
        {
            return new TokenCheck(TokenStatus.BadSignature, null);
        }

        DailyTokenPayload? payload;
        try
        {
            payload = JsonSerializer.Deserialize<DailyTokenPayload>(receivedPayloadBytes, CompactJsonOptions);
        }
        catch (JsonException)
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        if (payload is null || payload.UserOid is null || payload.PuzzleDate is null)
        {
            return new TokenCheck(TokenStatus.Malformed, null);
        }

        if (payload.Version != CurrentVersion)
        {
            return new TokenCheck(TokenStatus.UnsupportedVersion, null);
        }

        DateTime utc = nowUtc.Kind switch
        {
            DateTimeKind.Utc => nowUtc,
            DateTimeKind.Local => nowUtc.ToUniversalTime(),
            _ => DateTime.SpecifyKind(nowUtc, DateTimeKind.Utc)
        };
        long nowEpoch = new DateTimeOffset(utc, TimeSpan.Zero).ToUnixTimeSeconds();
        if (payload.ExpiresAtEpochSeconds < nowEpoch)
        {
            return new TokenCheck(TokenStatus.Expired, null);
        }

        if (payload.DailyPuzzleId != expectedPid)
        {
            return new TokenCheck(TokenStatus.PuzzleMismatch, null);
        }

        if (!string.Equals(payload.UserOid, expectedOid, StringComparison.Ordinal))
        {
            return new TokenCheck(TokenStatus.UserMismatch, null);
        }

        return new TokenCheck(TokenStatus.Valid, payload);
    }
}
