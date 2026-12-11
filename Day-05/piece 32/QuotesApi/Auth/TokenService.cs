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
/// Mints the tokens returned by /api/auth/login. A singleton: one instance for the life of the app.
///
/// Why IOptionsMonitor and not IOptions: a singleton never sees a later configuration change
/// through IOptions (it is read once), but IOptionsMonitor.CurrentValue always has the latest
/// value and OnChange tells us when it changes. So the token lifetimes follow a change.
///
/// What does NOT follow a change: issuer, audience and signing key. The code that checks incoming
/// tokens is wired once at startup with those values, so tokens signed with a new key would all be
/// rejected. They are copied when this service is created, and changing them needs a restart.
///
/// Times come from IClock, so a test can mint a token that is already expired.
/// </summary>
public sealed class TokenService : IDisposable
{
    private readonly IOptionsMonitor<JwtOptions> _options;
    private readonly IClock _clock;
    private readonly ILogger<TokenService> _logger;
    private readonly JsonWebTokenHandler _handler = new();

    // Fixed at startup (see above).
    private readonly string _issuer;
    private readonly string _audience;
    private readonly byte[] _signingKey;

    // The lifetimes in use, kept to log "old -> new" when they change.
    private int _accessTokenMinutes;
    private int _refreshTokenDays;
    private readonly IDisposable? _changeSubscription;

    public TokenService(IOptionsMonitor<JwtOptions> options, IClock clock, ILogger<TokenService> logger)
    {
        _options = options;
        _clock = clock;
        _logger = logger;

        JwtOptions startup = options.CurrentValue;
        _issuer = startup.Issuer;
        _audience = startup.Audience;
        _signingKey = startup.GetSigningKeyBytes();
        _accessTokenMinutes = startup.AccessTokenMinutes;
        _refreshTokenDays = startup.RefreshTokenDays;

        _changeSubscription = options.OnChange(OnJwtOptionsChanged);
    }

    public void Dispose() => _changeSubscription?.Dispose();

    // Never logs the options object itself: it holds the signing key.
    private void OnJwtOptionsChanged(JwtOptions changed, string? name)
    {
        _logger.LogInformation(
            "Jwt settings changed: access token {OldAccessMinutes} -> {NewAccessMinutes} minutes, " +
            "refresh token {OldRefreshDays} -> {NewRefreshDays} days. " +
            "Issuer, audience and signing key changes need a restart.",
            _accessTokenMinutes, changed.AccessTokenMinutes, _refreshTokenDays, changed.RefreshTokenDays);

        _accessTokenMinutes = changed.AccessTokenMinutes;
        _refreshTokenDays = changed.RefreshTokenDays;
    }

    public IssuedAccessToken CreateAccessToken(User user)
    {
        int accessTokenMinutes = _options.CurrentValue.AccessTokenMinutes;
        DateTime now = _clock.UtcNow.UtcDateTime;

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = _issuer,
            Audience = _audience,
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
            Expires = now.AddMinutes(accessTokenMinutes),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(_signingKey),
                SecurityAlgorithms.HmacSha256)
        };

        string token = _handler.CreateToken(descriptor);
        return new IssuedAccessToken(token, accessTokenMinutes * 60);
    }

    public IssuedRefreshToken CreateRefreshToken()
    {
        // 32 random bytes from the OS's cryptographic generator, as URL-safe text.
        string token = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        DateTime expiresAtUtc = _clock.UtcNow.UtcDateTime.AddDays(_options.CurrentValue.RefreshTokenDays);

        return new IssuedRefreshToken(token, HashRefreshToken(token), expiresAtUtc);
    }

    public static string HashRefreshToken(string token)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(token)));
    }
}
