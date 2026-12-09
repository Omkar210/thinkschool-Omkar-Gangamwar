using FluentAssertions;
using QuotesApi.Models;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The reuse-detection decision: what presenting a refresh token means. AuthService.RefreshAsync
/// acts on this answer (revoking the family and logging the security event on Reused); that part
/// needs the database and is covered by the integration tests.
/// </summary>
public class RefreshTokenTests
{
    private static readonly DateTime Now = new(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);
    private static readonly Guid Family = Guid.Parse("f0f0f0f0-0000-0000-0000-000000000001");

    [Fact]
    public void CheckForRefresh_ActiveTokenBeforeExpiry_ReturnsUsable()
    {
        var token = new RefreshToken(userId: 1, Family, "HASH-1", expiresAtUtc: Now.AddDays(7));

        RefreshTokenStatus status = token.CheckForRefresh(Now);

        status.Should().Be(RefreshTokenStatus.Usable);
    }

    [Fact]
    public void CheckForRefresh_OneTickBeforeExpiry_ReturnsUsable()
    {
        var token = new RefreshToken(1, Family, "HASH-1", expiresAtUtc: Now);

        RefreshTokenStatus status = token.CheckForRefresh(Now.AddTicks(-1));

        status.Should().Be(RefreshTokenStatus.Usable);
    }

    [Fact]
    public void CheckForRefresh_ExactlyAtExpiry_ReturnsExpired()
    {
        // "Expires at 10:00" means it no longer works at 10:00.
        var token = new RefreshToken(1, Family, "HASH-1", expiresAtUtc: Now);

        RefreshTokenStatus status = token.CheckForRefresh(Now);

        status.Should().Be(RefreshTokenStatus.Expired);
    }

    [Fact]
    public void CheckForRefresh_RevokedByLogout_ReturnsRevoked()
    {
        var token = new RefreshToken(1, Family, "HASH-1", Now.AddDays(7));
        token.Revoke(Now.AddMinutes(-5)); // logout: revoked, not replaced

        RefreshTokenStatus status = token.CheckForRefresh(Now);

        status.Should().Be(RefreshTokenStatus.Revoked);
    }

    [Fact]
    public void CheckForRefresh_TokenAlreadyExchangedOnce_ReturnsReused()
    {
        var token = new RefreshToken(1, Family, "HASH-1", Now.AddDays(7));
        token.Revoke(Now.AddMinutes(-5), replacedByTokenHash: "HASH-2"); // rotated to HASH-2

        RefreshTokenStatus status = token.CheckForRefresh(Now);

        status.Should().Be(RefreshTokenStatus.Reused);
    }

    /// <summary>
    /// The order of the checks is the security rule. A stolen token that has been rotated must be
    /// reported as Reused (theft: kill the family) even if it has also expired or been revoked.
    /// </summary>
    [Theory]
    [InlineData(true, true, RefreshTokenStatus.Reused)]   // replaced + expired  -> still theft
    [InlineData(true, false, RefreshTokenStatus.Reused)]  // replaced            -> theft
    [InlineData(false, true, RefreshTokenStatus.Revoked)] // logged out + expired -> revoked wins
    public void CheckForRefresh_SeveralConditionsAtOnce_ReusedBeatsRevokedBeatsExpired(
        bool replaced, bool expired, RefreshTokenStatus expected)
    {
        DateTime expiresAt = expired ? Now.AddDays(-1) : Now.AddDays(7);
        var token = new RefreshToken(1, Family, "HASH-1", expiresAt);
        token.Revoke(Now.AddDays(-2), replacedByTokenHash: replaced ? "HASH-2" : null);

        RefreshTokenStatus status = token.CheckForRefresh(Now);

        status.Should().Be(expected);
    }

    [Fact]
    public void Revoke_ActiveToken_RecordsTimeAndReplacement()
    {
        var token = new RefreshToken(1, Family, "HASH-1", Now.AddDays(7));

        token.Revoke(Now, replacedByTokenHash: "HASH-2");

        token.RevokedAtUtc.Should().Be(Now);
        token.ReplacedByTokenHash.Should().Be("HASH-2");
        token.IsRevoked.Should().BeTrue();
        token.WasReplaced.Should().BeTrue();
    }

    [Fact]
    public void Revoke_TokenAlreadyRotated_KeepsTheOriginalRecord()
    {
        // When reuse is detected, the whole family is revoked. That must not erase which token
        // replaced which (the evidence), so a second Revoke does nothing.
        var token = new RefreshToken(1, Family, "HASH-1", Now.AddDays(7));
        token.Revoke(Now, replacedByTokenHash: "HASH-2");

        token.Revoke(Now.AddHours(1));

        token.RevokedAtUtc.Should().Be(Now);
        token.ReplacedByTokenHash.Should().Be("HASH-2");
    }
}
