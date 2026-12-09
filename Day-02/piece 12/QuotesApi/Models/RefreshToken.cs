namespace QuotesApi.Models;

/// <summary>
/// A refresh token issued at login. Only its SHA-256 hash is stored: someone who reads the
/// database cannot use it. (SHA-256 is enough here, unlike passwords, because the token is 32
/// random bytes and cannot be guessed.)
/// Exchanging it for a new access token, single-use with rotation, is not built yet.
/// </summary>
public sealed class RefreshToken
{
    // Used by EF Core when loading from the database.
    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public RefreshToken(int userId, string tokenHash, DateTime expiresAtUtc)
    {
        UserId = userId;
        TokenHash = tokenHash;
        ExpiresAtUtc = expiresAtUtc;
    }

    public int Id { get; private set; }
    public int UserId { get; private set; }
    public string TokenHash { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }
}
