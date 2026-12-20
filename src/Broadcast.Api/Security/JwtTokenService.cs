using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;

namespace Broadcast.Api.Security;

public sealed record IssuedJwtToken(string Token, string Username, string Role, DateTimeOffset ExpiresAt);
public sealed record ValidatedJwtClaims(string Username, string Role, DateTimeOffset ExpiresAt);

public sealed class JwtTokenService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly byte[] _signingKeyBytes;
    private readonly TimeSpan _lifetime;
    private readonly TimeProvider _timeProvider;

    public JwtTokenService(IOptions<AuthOptions> options, TimeProvider timeProvider)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(timeProvider);

        var auth = options.Value;
        _timeProvider = timeProvider;
        _lifetime = auth.TokenLifetimeMinutes > 0
            ? TimeSpan.FromMinutes(auth.TokenLifetimeMinutes)
            : TimeSpan.FromHours(8);

        if (!string.IsNullOrWhiteSpace(auth.SigningKey))
        {
            _signingKeyBytes = SHA256.HashData(Encoding.UTF8.GetBytes(auth.SigningKey));
        }
        else
        {
            _signingKeyBytes = RandomNumberGenerator.GetBytes(32);
        }
    }

    public IssuedJwtToken IssueToken(string username, string role)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        ArgumentException.ThrowIfNullOrWhiteSpace(role);

        var now = _timeProvider.GetUtcNow();
        var expiresAt = now.Add(_lifetime);

        var headerJson = JsonSerializer.Serialize(new JwtHeader("HS256", "JWT"), JsonOptions);
        var payloadJson = JsonSerializer.Serialize(
            new JwtPayload(
                Sub: username,
                Role: role,
                Iat: now.ToUnixTimeSeconds(),
                Exp: expiresAt.ToUnixTimeSeconds()),
            JsonOptions);

        var headerSegment = Base64UrlEncode(Encoding.UTF8.GetBytes(headerJson));
        var payloadSegment = Base64UrlEncode(Encoding.UTF8.GetBytes(payloadJson));
        var signingInput = $"{headerSegment}.{payloadSegment}";
        var signature = ComputeHmac(signingInput);
        var token = $"{signingInput}.{Base64UrlEncode(signature)}";

        return new IssuedJwtToken(token, username, role, expiresAt);
    }

    public ValidatedJwtClaims? ValidateToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var parts = token.Split('.');
        if (parts.Length != 3)
        {
            return null;
        }

        byte[] providedSignature;
        try
        {
            providedSignature = Base64UrlDecode(parts[2]);
        }
        catch (FormatException)
        {
            return null;
        }

        var expectedSignature = ComputeHmac($"{parts[0]}.{parts[1]}");
        if (providedSignature.Length != expectedSignature.Length ||
            !CryptographicOperations.FixedTimeEquals(providedSignature, expectedSignature))
        {
            return null;
        }

        try
        {
            var payloadBytes = Base64UrlDecode(parts[1]);
            var payload = JsonSerializer.Deserialize<JwtPayload>(payloadBytes, JsonOptions);
            if (payload is null ||
                string.IsNullOrWhiteSpace(payload.Sub) ||
                string.IsNullOrWhiteSpace(payload.Role))
            {
                return null;
            }

            var expiresAt = DateTimeOffset.FromUnixTimeSeconds(payload.Exp);
            if (expiresAt <= _timeProvider.GetUtcNow())
            {
                return null;
            }

            return new ValidatedJwtClaims(payload.Sub, payload.Role, expiresAt);
        }
        catch
        {
            return null;
        }
    }

    public static bool FixedTimeEquals(string left, string right)
    {
        var leftBytes = Encoding.UTF8.GetBytes(left);
        var rightBytes = Encoding.UTF8.GetBytes(right);
        return leftBytes.Length == rightBytes.Length &&
               CryptographicOperations.FixedTimeEquals(leftBytes, rightBytes);
    }

    private byte[] ComputeHmac(string data)
    {
        using var hmac = new HMACSHA256(_signingKeyBytes);
        return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
    }

    private static string Base64UrlEncode(byte[] bytes) =>
        Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    private static byte[] Base64UrlDecode(string value)
    {
        var padded = value.Replace('-', '+').Replace('_', '/');
        var remainder = padded.Length % 4;
        if (remainder == 2) padded += "==";
        else if (remainder == 3) padded += "=";
        else if (remainder != 0) throw new FormatException("Invalid Base64Url string.");
        return Convert.FromBase64String(padded);
    }

    private sealed record JwtHeader(
        [property: JsonPropertyName("alg")] string Alg,
        [property: JsonPropertyName("typ")] string Typ);

    private sealed record JwtPayload(
        [property: JsonPropertyName("sub")] string Sub,
        [property: JsonPropertyName("role")] string Role,
        [property: JsonPropertyName("iat")] long Iat,
        [property: JsonPropertyName("exp")] long Exp);
}
