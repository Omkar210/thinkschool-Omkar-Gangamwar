using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Auth;

public sealed record IssuedAccessToken(string Token, int ExpiresInSeconds);

public sealed record IssuedRefreshToken(string Token, string TokenHash, DateTime ExpiresAtUtc);

/// <summary>
/// Mints the tokens returned by /api/auth/login. Singleton: it only reads options and the clock.
/// Times come from IClock, so a test can mint a token that is already expired.
/// </summary>
public sealed class TokenService(IOptions<JwtOptions> options, IClock clock)
{
    private readonly JsonWebTokenHandler _handler = new();

    public IssuedAccessToken CreateAccessToken(User user)
    {
        JwtOptions jwt = options.Value;
        DateTime now = clock.UtcNow.UtcDateTime;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Claims = new Dictionary<string, object>
            {
                [JwtRegisteredClaimNames.Sub] = user.Id.ToString(),
                [JwtRegisteredClaimNames.Email] = user.Email,
                // What this token may do. Every account we issue tokens to is an internal
                // caller allowed to write quotes. Space-separated if more scopes are added
                // (RFC 9068), which is how QuotePolicies.HasScope reads it.
                ["scope"] = QuotePolicies.WriteScope,
                // A unique id per token: lets a future revocation list name one token.
                [JwtRegisteredClaimNames.Jti] = Guid.NewGuid().ToString()
            },
            IssuedAt = now,
            NotBefore = now,
            Expires = now.AddMinutes(jwt.AccessTokenMinutes),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(jwt.GetSigningKeyBytes()),
                SecurityAlgorithms.HmacSha256)
        };

        string token = _handler.CreateToken(descriptor);
        return new IssuedAccessToken(token, jwt.AccessTokenMinutes * 60);
    }

    public IssuedRefreshToken CreateRefreshToken()
    {
        // 32 random bytes from the OS's cryptographic generator, as URL-safe text.
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTime expiresAtUtc = clock.UtcNow.UtcDateTime.AddDays(options.Value.RefreshTokenDays);

        return new IssuedRefreshToken(token, HashRefreshToken(token), expiresAtUtc);
    }

    public static string HashRefreshToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
