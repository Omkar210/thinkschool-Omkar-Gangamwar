using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Auth;

/// <summary>
/// Checks an email and password and, if they match, issues an access token and a refresh token.
/// Scoped, because it uses the DbContext.
/// </summary>
public sealed class LoginService(QuotesDbContext db, TokenService tokens, ILogger<LoginService> logger)
{
    // Checked when the email is unknown, so "no such user" takes as long as "wrong password".
    // Without it, the response time would tell an attacker which emails have accounts.
    private static readonly string DummyPasswordHash = BCrypt.Net.BCrypt.HashPassword("not-a-real-password");

    /// <summary>Returns the tokens, or null if the email or password is wrong (never says which).</summary>
    public async Task<LoginResponse?> LoginAsync(string email, string password, CancellationToken ct)
    {
        string normalizedEmail = User.NormalizeEmail(email);

        User? user = await db.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Email == normalizedEmail, ct);

        if (user is null)
        {
            BCrypt.Net.BCrypt.Verify(password, DummyPasswordHash);
            logger.LogInformation("Login failed: unknown email");
            return null;
        }

        if (!BCrypt.Net.BCrypt.Verify(password, user.PasswordHash))
        {
            logger.LogInformation("Login failed: wrong password for user {UserId}", user.Id);
            return null;
        }

        IssuedAccessToken accessToken = tokens.CreateAccessToken(user);
        IssuedRefreshToken refreshToken = tokens.CreateRefreshToken();

        db.RefreshTokens.Add(new RefreshToken(user.Id, refreshToken.TokenHash, refreshToken.ExpiresAtUtc));
        await db.SaveChangesAsync(ct);

        logger.LogInformation("User {UserId} logged in", user.Id);

        return new LoginResponse(accessToken.Token, refreshToken.Token, accessToken.ExpiresInSeconds);
    }
}
