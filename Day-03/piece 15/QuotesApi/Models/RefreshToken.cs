namespace QuotesApi.Models;

/// <summary>
/// A refresh token. Only its SHA-256 hash is stored: someone who reads the database cannot use
/// it. (SHA-256 is enough here, unlike passwords, because the token is 32 random bytes.)
///
/// Tokens are single-use. Refreshing revokes this token and records which token replaced it.
/// Every token that descends from one login shares a <see cref="FamilyId"/>, so if an old,
/// already-replaced token is presented again, the whole family can be revoked at once.
/// </summary>
public sealed class RefreshToken
{
    // Used by EF Core when loading from the database.
    private RefreshToken()
    {
        TokenHash = string.Empty;
    }

    public RefreshToken(int userId, Guid familyId, string tokenHash, DateTime expiresAtUtc)
    {
        UserId = userId;
        FamilyId = familyId;
        TokenHash = tokenHash;
        ExpiresAtUtc = expiresAtUtc;
    }

    public int Id { get; private set; }
    public int UserId { get; private set; }

    /// <summary>Same for every token in one login's chain of refreshes.</summary>
    public Guid FamilyId { get; private set; }

    public string TokenHash { get; private set; }
    public DateTime ExpiresAtUtc { get; private set; }

    /// <summary>When it stopped working: rotated, logged out, or killed with its family.</summary>
    public DateTime? RevokedAtUtc { get; private set; }

    /// <summary>Hash of the token that replaced this one. Set only when it was rotated.</summary>
    public string? ReplacedByTokenHash { get; private set; }

    public bool IsRevoked => RevokedAtUtc is not null;

    /// <summary>True if this token was already exchanged once. Seeing it again means it leaked.</summary>
    public bool WasReplaced => ReplacedByTokenHash is not null;

    public bool IsExpired(DateTime nowUtc) => nowUtc >= ExpiresAtUtc;

    /// <summary>
    /// Revokes the token. Does nothing if it is already revoked, so revoking a family never
    /// overwrites the record of which token replaced which.
    /// </summary>
    public void Revoke(DateTime nowUtc, string? replacedByTokenHash = null)
    {
        if (IsRevoked)
            return;

        RevokedAtUtc = nowUtc;
        ReplacedByTokenHash = replacedByTokenHash;
    }
}
