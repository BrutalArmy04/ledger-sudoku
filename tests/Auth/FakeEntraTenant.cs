using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using LedgerSudoku.Api.Auth;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LedgerSudoku.Tests.Auth;

// Publishes metadata and signs tokens the way a tenant does. No request leaves the process.
internal sealed class FakeEntraTenant : HttpMessageHandler
{
    public const string TenantId = "11111111-1111-4111-8111-111111111111";
    public const string ApiClientId = "22222222-2222-4222-8222-222222222222";
    public const string UserId = "3f2504e0-4f89-41d3-9a0c-0305e82c3301";
    public const string Scope = "games.access";
    public const string Issuer = $"https://{TenantId}.ciamlogin.com/{TenantId}/v2.0";
    public const string Authority = $"https://contoso.ciamlogin.com/{TenantId}/v2.0";
    private const string KeysAddress = $"https://contoso.ciamlogin.com/{TenantId}/discovery/v2.0/keys";

    private (string Id, RSA Key) _current = ("key-1", RSA.Create(2048));
    private int _requests;

    public int Requests => Volatile.Read(ref _requests);

    public bool Unreachable { get; set; }

    public RSA PublishedKey => _current.Key;

    public void RotateKey() => _current = ("key-2", RSA.Create(2048));

    public static Dictionary<string, string?> Settings() => new()
    {
        ["Auth:Mode"] = AuthExtensions.EntraMode,
        [EntraAuthSettings.AuthorityKey] = Authority,
        [EntraAuthSettings.TenantIdKey] = TenantId,
        [EntraAuthSettings.AudienceKey] = ApiClientId,
        [EntraAuthSettings.RequiredScopeKey] = Scope
    };

    // The real Program in Production. The database address cannot be reached unless one is given.
    public WebApplicationFactory<Program> CreateApi(string? connectionString = null, string? useTokenName = null) =>
        new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.UseEnvironment(Environments.Production);
            foreach ((string key, string? value) in Settings())
            {
                builder.UseSetting(key, value);
            }

            builder.UseSetting(EntraAuthSettings.UseTokenNameKey, useTokenName);
            builder.UseSetting("Hmac:SigningKey", Convert.ToBase64String(new byte[32]));
            builder.UseSetting("Messaging:Provider", "ServiceBus");
            builder.UseSetting("ServiceBus:FullyQualifiedNamespace", "example.invalid");
            builder.UseSetting("BlobStorage:ServiceUri", "https://example.invalid");
            builder.UseSetting(
                "ConnectionStrings:DefaultConnection",
                connectionString ?? "Server=example.invalid;Database=None;Encrypt=True;Connect Timeout=1");
            builder.ConfigureTestServices(services => services.Configure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = this));
        });

    public static Dictionary<string, object?> Claims(params (string Name, object? Value)[] changes)
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;
        var claims = new Dictionary<string, object?>
        {
            ["iss"] = Issuer,
            ["aud"] = ApiClientId,
            ["tid"] = TenantId,
            ["oid"] = UserId,
            ["sub"] = "pairwise-subject",
            ["name"] = "Alice",
            ["preferred_username"] = "alice@example.com",
            ["scp"] = Scope,
            ["ver"] = "2.0",
            ["iat"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["nbf"] = now.AddMinutes(-1).ToUnixTimeSeconds(),
            ["exp"] = now.AddHours(1).ToUnixTimeSeconds()
        };

        foreach ((string name, object? value) in changes)
        {
            if (value is null)
            {
                claims.Remove(name);
            }
            else
            {
                claims[name] = value;
            }
        }

        return claims;
    }

    public string Token(params (string Name, object? Value)[] changes) => Sign(Claims(changes), _current.Key);

    // Written by hand, because token libraries refuse to create several of the broken tokens.
    public string Sign(Dictionary<string, object?> claims, RSA key, string algorithm = "RS256", string? keyId = null)
    {
        string content = Encode(new { alg = algorithm, typ = "JWT", kid = keyId ?? _current.Id }) + "." + Encode(claims);
        byte[] data = Encoding.ASCII.GetBytes(content);
        byte[] signature = algorithm switch
        {
            "none" => [],
            "HS256" => HMACSHA256.HashData(key.ExportSubjectPublicKeyInfo(), data),
            "RS512" => key.SignData(data, HashAlgorithmName.SHA512, RSASignaturePadding.Pkcs1),
            _ => key.SignData(data, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
        };

        return content + "." + Base64Url(signature);
    }

    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _requests);
        if (Unreachable)
        {
            throw new HttpRequestException("The tenant is unreachable.");
        }

        RSAParameters key = _current.Key.ExportParameters(includePrivateParameters: false);
        object? body = request.RequestUri!.AbsoluteUri switch
        {
            $"{Authority}/.well-known/openid-configuration" => new { issuer = Issuer, jwks_uri = KeysAddress },
            KeysAddress => new
            {
                keys = new[]
                {
                    new { kty = "RSA", use = "sig", kid = _current.Id, n = Base64Url(key.Modulus!), e = Base64Url(key.Exponent!) }
                }
            },
            _ => null
        };

        return Task.FromResult(body is null
            ? new HttpResponseMessage(HttpStatusCode.NotFound)
            : new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(JsonSerializer.Serialize(body), Encoding.UTF8, "application/json")
            });
    }

    private static string Encode(object value) => Base64Url(JsonSerializer.SerializeToUtf8Bytes(value));

    private static string Base64Url(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}
