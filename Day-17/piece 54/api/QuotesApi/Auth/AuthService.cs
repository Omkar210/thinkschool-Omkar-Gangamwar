using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Telemetry;
using QuotesApi.Time;

namespace QuotesApi.Auth;

/// <summary>
/// Login, refresh and logout. Scoped, because it uses the DbContext.
/// Every method returns null (or does nothing) on failure and never says why, so a caller cannot
/// tell "unknown token" from "expired" from "revoked".
/// </summary>
public sealed class AuthService(
    QuotesDbContext db,
    TokenService tokens,
    IClock clock,
    ILogger<AuthService> logger)
{
    /// <summary>A named event id, so security tooling can alert on it without parsing messages.</summary>
    public static readonly EventId RefreshTokenReuseDetected = new(4001, nameof(RefreshTokenReuseDetected));

    // Checked when the email is unknown, so "no such user" takes as long as "wrong password".
    // Without it, the response time would tell an attacker which emails have accounts.
    private static readonly string DummyPasswordHash = BCrypt.Net.BCrypt.HashPassword("not-a-real-password");

    public async Task<LoginResponse?> LoginAsync(string email, string password, CancellationToken ct)
    {
        string normalizedEmail = User.NormalizeEmail(email);

        User? user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null)
        {
            VerifyPassword(password, DummyPasswordHash, userId: null);
            logger.LogInformation("Login failed: unknown email");
            return null;
        }

        if (!VerifyPassword(password, user.PasswordHash, user.Id))
        {
            logger.LogInformation("Login failed: wrong password for user {UserId}", user.Id);
            return null;
        }

        // Each login starts a new family; every refresh after it stays in that family.
        (LoginResponse response, _) = IssueTokens(user, Guid.NewGuid());
        await db.SaveChangesAsync(ct);

        logger.LogInformation("User {UserId} logged in", user.Id);
        return response;
    }

    /// <summary>
    /// The BCrypt check, in its own trace span. It is deliberately slow CPU work (tens to hundreds
    /// of ms) that no automatic instrumentation sees, so without this span a slow login would show
    /// a gap between the database spans with no explanation.
    /// Tags: the user id when the email matched a user (null for the dummy check of an unknown
    /// email) and the result. Never the email or the password: traces leave the process.
    /// </summary>
    private static bool VerifyPassword(string password, string passwordHash, int? userId)
    {
        using Activity? activity = QuotesApiTelemetry.ActivitySource.StartActivity("verify-password");
        if (userId is not null)
        {
            activity?.SetTag("user.id", userId.Value);
        }

        bool valid = BCrypt.Net.BCrypt.Verify(password, passwordHash);
        activity?.SetTag("auth.password_valid", valid);
        return valid;
    }

    /// <summary>
    /// Exchanges a refresh token for a new access + refresh pair. The presented token is used up:
    /// it is revoked and records which token replaced it.
    /// </summary>
    public async Task<LoginResponse?> RefreshAsync(string refreshToken, CancellationToken ct)
    {
        DateTime now = clock.UtcNow.UtcDateTime;
        string tokenHash = TokenService.HashRefreshToken(refreshToken);

        // The token and its user in ONE query. A refresh token can't exist without its user (the
        // foreign key deletes a user's tokens with the user), so a single join returns both or
        // neither. The old version used two queries and needed an "if (user is null)" branch for
        // the instant between them: unreachable in practice, and impossible to test honestly.
        var match = await (
                from token in db.RefreshTokens
                join owner in db.Users on token.UserId equals owner.Id
                where token.TokenHash == tokenHash
                select new { Token = token, User = owner })
            .FirstOrDefaultAsync(ct);

        if (match is null)
        {
            logger.LogInformation("Refresh failed: unknown token");
            return null;
        }

        // Tracked by EF (it came from a query without AsNoTracking), so Revoke below is saved.
        RefreshToken stored = match.Token;
        User user = match.User;

        // The decision (and its order: reuse before revoked before expired) lives in
        // RefreshToken.CheckForRefresh, where it is unit-tested. This method only acts on it.
        switch (stored.CheckForRefresh(now))
        {
            case RefreshTokenStatus.Reused:
            {
                // A token that was already exchanged should never come back: either the user's
                // copy or the attacker's copy is now in use, and we can't tell which. So end the
                // whole family; the user logs in again.
                int revokedCount = await RevokeFamilyAsync(stored, now, ct);

                logger.LogWarning(
                    RefreshTokenReuseDetected,
                    "SECURITY: replaced refresh token {RefreshTokenId} was presented again for user {UserId}. " +
                    "Revoked {RevokedCount} active token(s) in family {FamilyId}; the user must log in again.",
                    stored.Id,
                    stored.UserId,
                    revokedCount,
                    stored.FamilyId);

                return null;
            }

            case RefreshTokenStatus.Revoked:
                logger.LogInformation("Refresh failed: token {RefreshTokenId} was revoked", stored.Id);
                return null;

            case RefreshTokenStatus.Expired:
                logger.LogInformation("Refresh failed: token {RefreshTokenId} expired", stored.Id);
                return null;

            case RefreshTokenStatus.Usable:
                break;
        }

        (LoginResponse response, string newTokenHash) = IssueTokens(user, stored.FamilyId);
        stored.Revoke(now, replacedByTokenHash: newTokenHash);

        try
        {
            // One SaveChanges = one transaction: the new token is stored and the old one is
            // revoked together, or neither happens.
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateConcurrencyException)
        {
            // Another request rotated this same token between our read and our save (RevokedAtUtc
            // is a concurrency token). That request won; this one gets nothing.
            logger.LogInformation("Refresh failed: token {RefreshTokenId} was used by a concurrent request", stored.Id);
            return null;
        }

        logger.LogInformation("User {UserId} refreshed tokens in family {FamilyId}", user.Id, stored.FamilyId);
        return response;
    }

    /// <summary>Revokes the token if it is active. Unknown or already-revoked tokens are ignored.</summary>
    public async Task LogoutAsync(string refreshToken, CancellationToken ct)
    {
        string tokenHash = TokenService.HashRefreshToken(refreshToken);
        RefreshToken? stored = await db.RefreshTokens.FirstOrDefaultAsync(t => t.TokenHash == tokenHash, ct);

        if (stored is null || stored.IsRevoked)
            return;

        stored.Revoke(clock.UtcNow.UtcDateTime);
        await db.SaveChangesAsync(ct);

        logger.LogInformation("User {UserId} logged out; refresh token {RefreshTokenId} revoked", stored.UserId, stored.Id);
    }

    private (LoginResponse Response, string RefreshTokenHash) IssueTokens(User user, Guid familyId)
    {
        IssuedAccessToken accessToken = tokens.CreateAccessToken(user);
        IssuedRefreshToken refreshToken = tokens.CreateRefreshToken();

        db.RefreshTokens.Add(new RefreshToken(user.Id, familyId, refreshToken.TokenHash, refreshToken.ExpiresAtUtc));

        var response = new LoginResponse(accessToken.Token, refreshToken.Token, accessToken.ExpiresInSeconds);
        return (response, refreshToken.TokenHash);
    }

    private async Task<int> RevokeFamilyAsync(RefreshToken reused, DateTime now, CancellationToken ct)
    {
        // UserId as well as FamilyId: a family should never span users, and this keeps the
        // damage contained even if it ever did.
        List<RefreshToken> activeInFamily = await db.RefreshTokens
            .Where(t => t.FamilyId == reused.FamilyId && t.UserId == reused.UserId && t.RevokedAtUtc == null)
            .ToListAsync(ct);

        foreach (RefreshToken token in activeInFamily)
            token.Revoke(now);

        await db.SaveChangesAsync(ct);
        return activeInFamily.Count;
    }
}
