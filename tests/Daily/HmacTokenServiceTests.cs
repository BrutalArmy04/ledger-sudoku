using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using LedgerSudoku.Core.Daily;
using Xunit;

namespace LedgerSudoku.Tests.Daily;

public sealed class HmacTokenServiceTests
{
    private static readonly byte[] TestKey = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
    private static readonly DateTime IssuedUtc = new(2026, 12, 15, 12, 0, 0, DateTimeKind.Utc);
    private static readonly long IssuedEpoch = new DateTimeOffset(IssuedUtc).ToUnixTimeSeconds();
    private static readonly long ExpiresEpoch = new DateTimeOffset(IssuedUtc.AddHours(24)).ToUnixTimeSeconds();

    [Fact]
    public void CreateAndVerify_ValidToken_RoundTripsAndUsesExactCompactFieldOrder()
    {
        var service = HmacTokenService.FromBase64(Convert.ToBase64String(TestKey));
        var pid = Guid.CreateVersion7(new DateTimeOffset(IssuedUtc));
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);

        string token = service.Create(payload);

        // No padding, single dot
        Assert.DoesNotContain('=', token);
        string[] parts = token.Split('.');
        Assert.Equal(2, parts.Length);

        string decodedJson = Encoding.UTF8.GetString(Base64Url.DecodeFromChars(parts[0]));
        Assert.Equal(
            $"{{\"v\":1,\"pid\":\"{pid:D}\",\"oid\":\"user-1\",\"d\":\"2026-12-15\",\"iat\":{IssuedEpoch},\"exp\":{ExpiresEpoch}}}",
            decodedJson);

        TokenCheck check = service.Verify(token, pid, "user-1", IssuedUtc.AddMinutes(10));
        Assert.True(check.IsValid);
        Assert.Equal(TokenStatus.Valid, check.Status);
        Assert.Equal(payload, check.Payload);

        // Boundary: exp == nowUtc is still valid
        TokenCheck atBoundary = service.Verify(token, pid, "user-1", IssuedUtc.AddHours(24));
        Assert.Equal(TokenStatus.Valid, atBoundary.Status);
    }

    [Fact]
    public void Create_RepeatedWithSamePayload_ProducesIdenticalToken()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);

        string first = service.Create(payload);
        string second = service.Create(payload);

        Assert.Equal(first, second);
    }

    [Fact]
    public void Verify_TamperedPayload_ReturnsBadSignature()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        string[] parts = token.Split('.');
        byte[] tamperedBytes = Encoding.UTF8.GetBytes(
            $"{{\"v\":1,\"pid\":\"{pid:D}\",\"oid\":\"user-2\",\"d\":\"2026-12-15\",\"iat\":{IssuedEpoch},\"exp\":{ExpiresEpoch}}}");
        string tamperedToken = $"{Base64Url.EncodeToString(tamperedBytes)}.{parts[1]}";

        TokenCheck check = service.Verify(tamperedToken, pid, "user-2", IssuedUtc.AddMinutes(5));
        Assert.False(check.IsValid);
        Assert.Equal(TokenStatus.BadSignature, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_TamperedSignature_ReturnsBadSignature()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        string[] parts = token.Split('.');
        byte[] sig = Base64Url.DecodeFromChars(parts[1]);
        sig[0] ^= 0xFF;
        string tamperedToken = $"{parts[0]}.{Base64Url.EncodeToString(sig)}";

        TokenCheck check = service.Verify(tamperedToken, pid, "user-1", IssuedUtc.AddMinutes(5));
        Assert.Equal(TokenStatus.BadSignature, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_WrongPuzzleId_ReturnsPuzzleMismatch()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        TokenCheck check = service.Verify(token, Guid.NewGuid(), "user-1", IssuedUtc.AddMinutes(5));
        Assert.Equal(TokenStatus.PuzzleMismatch, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_WrongUserOid_ReturnsUserMismatch()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        TokenCheck check = service.Verify(token, pid, "user-other", IssuedUtc.AddMinutes(5));
        Assert.Equal(TokenStatus.UserMismatch, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_ExpiredToken_ReturnsExpired()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(1, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        TokenCheck check = service.Verify(token, pid, "user-1", IssuedUtc.AddHours(24).AddSeconds(1));
        Assert.Equal(TokenStatus.Expired, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_UnsupportedVersion_ReturnsUnsupportedVersion()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        var payload = new DailyTokenPayload(2, pid, "user-1", "2026-12-15", IssuedEpoch, ExpiresEpoch);
        string token = service.Create(payload);

        TokenCheck check = service.Verify(token, pid, "user-1", IssuedUtc.AddMinutes(5));
        Assert.Equal(TokenStatus.UnsupportedVersion, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void Verify_SignedNonCanonicalJson_VerifiesOverReceivedPayloadBytes()
    {
        var service = new HmacTokenService(TestKey);
        var pid = Guid.NewGuid();
        // Reordered keys + whitespace: re-serialization would produce different bytes
        byte[] rawPayload = Encoding.UTF8.GetBytes(
            $"{{ \"exp\": {ExpiresEpoch}, \"iat\": {IssuedEpoch}, \"d\": \"2026-12-15\", \"oid\": \"user-1\", \"pid\": \"{pid:D}\", \"v\": 1 }}");
        byte[] sig = HMACSHA256.HashData(TestKey, rawPayload);
        string token = $"{Base64Url.EncodeToString(rawPayload)}.{Base64Url.EncodeToString(sig)}";

        TokenCheck check = service.Verify(token, pid, "user-1", IssuedUtc.AddMinutes(5));
        Assert.Equal(TokenStatus.Valid, check.Status);
        Assert.NotNull(check.Payload);
        Assert.Equal(pid, check.Payload.DailyPuzzleId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nodotatall")]
    [InlineData(".onlysig")]
    [InlineData("onlypayload.")]
    [InlineData("a.b.c")]
    [InlineData("not!base64.AAAA")]
    [InlineData("AAAA.not!base64")]
    [InlineData("AAAA==.BBBB==")]
    public void Verify_MalformedToken_ReturnsMalformed(string? token)
    {
        var service = new HmacTokenService(TestKey);
        TokenCheck check = service.Verify(token, Guid.NewGuid(), "user-1", IssuedUtc);

        Assert.Equal(TokenStatus.Malformed, check.Status);
        Assert.Null(check.Payload);
    }

    [Fact]
    public void ConstructorAndFromBase64_KeyTooShortOrInvalid_ThrowsArgumentException()
    {
        Assert.Throws<ArgumentNullException>(() => new HmacTokenService(null!));
        Assert.Throws<ArgumentException>(() => new HmacTokenService(new byte[31]));
        Assert.Throws<ArgumentException>(() => HmacTokenService.FromBase64(""));
        Assert.Throws<ArgumentException>(() => HmacTokenService.FromBase64("not-base64!!!"));
        Assert.Throws<ArgumentException>(() => HmacTokenService.FromBase64(Convert.ToBase64String(new byte[16])));
    }
}
