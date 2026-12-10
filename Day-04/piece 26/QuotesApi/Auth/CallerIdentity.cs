using System.Security.Claims;

namespace QuotesApi.Auth;

/// <summary>
/// Turns a validated token's claims into one stable id for "who is this", used to record and
/// check quote ownership. The two issuers number their users differently, so each id says
/// where it came from:
///   - Entra ID: "entra:{tid}:{oid}". "oid" is the user's id in the tenant and is the same in
///     every app and token version; "sub" is not (Entra makes it different per app).
///   - Our own tokens: "local:{sub}", where "sub" is the Users table id.
/// Without the prefix, local user 7 and an Entra user whose id happened to be "7" would be the
/// same owner.
/// </summary>
public static class CallerIdentity
{
    /// <summary>The caller's owner id, or null if the token names no user.</summary>
    public static string? GetOwnerId(ClaimsPrincipal user)
    {
        // Safe to trust: the principal only exists after the token's signature was checked,
        // and our own tokens never contain "tid"/"oid" (TokenService doesn't add them), so a
        // local token can't claim to be an Entra user.
        string? tenantId = user.FindFirst("tid")?.Value;
        string? objectId = user.FindFirst("oid")?.Value;
        if (!string.IsNullOrEmpty(tenantId) && !string.IsNullOrEmpty(objectId))
            return $"entra:{tenantId}:{objectId}";

        string? subject = user.FindFirst("sub")?.Value;
        if (!string.IsNullOrEmpty(subject))
            return $"local:{subject}";

        return null;
    }
}
