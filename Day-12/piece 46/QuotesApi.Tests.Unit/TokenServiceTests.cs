using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.IdentityModel.JsonWebTokens;
using NSubstitute;
using QuotesApi.Auth;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// TokenService reads the time from IClock. Each test stubs the clock with NSubstitute at a fixed
/// moment, so expiry times are exact and the tests never depend on when they run.
/// </summary>
public class TokenServiceTests
{
    private static readonly DateTimeOffset FixedNow = new(2026, 3, 1, 10, 0, 0, TimeSpan.Zero);
    private static readonly string SigningKey = Convert.ToBase64String(new byte[32]);

    [Fact]
    public void CreateAccessToken_AtFixedTime_IsIssuedNowAndExpiresAfterConfiguredMinutes()
    {
        // Arrange
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var options = new TestOptionsMonitor<JwtOptions>(new JwtOptions
        {
            Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = SigningKey, AccessTokenMinutes = 15
        });
        var service = new TokenService(options, clock, NullLogger<TokenService>.Instance);

        // Act
        IssuedAccessToken issued = service.CreateAccessToken(new User("alice@example.com", "hash"));

        // Assert
        JsonWebToken jwt = new JsonWebTokenHandler().ReadJsonWebToken(issued.Token);
        jwt.IssuedAt.Should().Be(FixedNow.UtcDateTime);
        jwt.ValidFrom.Should().Be(FixedNow.UtcDateTime);
        jwt.ValidTo.Should().Be(FixedNow.UtcDateTime.AddMinutes(15));
        issued.ExpiresInSeconds.Should().Be(900);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(60)]
    public void CreateAccessToken_ConfiguredLifetime_ExpiresExactlyThatManyMinutesLater(int minutes)
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var options = new TestOptionsMonitor<JwtOptions>(new JwtOptions
        {
            Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = SigningKey, AccessTokenMinutes = minutes
        });
        var service = new TokenService(options, clock, NullLogger<TokenService>.Instance);

        IssuedAccessToken issued = service.CreateAccessToken(new User("alice@example.com", "hash"));

        new JsonWebTokenHandler().ReadJsonWebToken(issued.Token).ValidTo.Should().Be(FixedNow.UtcDateTime.AddMinutes(minutes));
        issued.ExpiresInSeconds.Should().Be(minutes * 60);
    }

    [Fact]
    public void CreateAccessToken_ForUser_CarriesIssuerAudienceSubjectEmailAndWriteScope()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var options = new TestOptionsMonitor<JwtOptions>(new JwtOptions { Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = SigningKey });
        var service = new TokenService(options, clock, NullLogger<TokenService>.Instance);
        var user = new User("Alice@Example.com", "hash");

        IssuedAccessToken issued = service.CreateAccessToken(user);

        JsonWebToken jwt = new JsonWebTokenHandler().ReadJsonWebToken(issued.Token);
        jwt.Issuer.Should().Be("QuotesApi");
        jwt.Audiences.Should().ContainSingle().Which.Should().Be("QuotesApi");
        jwt.Subject.Should().Be(user.Id.ToString());
        jwt.GetClaim("email").Value.Should().Be("alice@example.com"); // stored normalized
        jwt.GetClaim("scope").Value.Should().Be("quotes.write");
        jwt.Alg.Should().Be("HS256");
    }

    [Fact]
    public void CreateAccessToken_CalledTwice_GivesEachTokenItsOwnId()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var options = new TestOptionsMonitor<JwtOptions>(new JwtOptions { Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = SigningKey });
        var service = new TokenService(options, clock, NullLogger<TokenService>.Instance);
        var user = new User("alice@example.com", "hash");

        string first = service.CreateAccessToken(user).Token;
        string second = service.CreateAccessToken(user).Token;

        var handler = new JsonWebTokenHandler();
        handler.ReadJsonWebToken(first).Id.Should().NotBe(handler.ReadJsonWebToken(second).Id);
    }

    [Fact]
    public void CreateRefreshToken_AtFixedTime_ExpiresAfterConfiguredDays()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var options = new TestOptionsMonitor<JwtOptions>(new JwtOptions { SigningKey = SigningKey, RefreshTokenDays = 7 });
        var service = new TokenService(options, clock, NullLogger<TokenService>.Instance);

        IssuedRefreshToken issued = service.CreateRefreshToken();

        issued.ExpiresAtUtc.Should().Be(FixedNow.UtcDateTime.AddDays(7));
        issued.ExpiresAtUtc.Kind.Should().Be(DateTimeKind.Utc);
    }

    [Fact]
    public void CreateRefreshToken_Always_StoresOnlyTheHashOfTheToken()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var service = new TokenService(new TestOptionsMonitor<JwtOptions>(new JwtOptions { SigningKey = SigningKey }), clock, NullLogger<TokenService>.Instance);

        IssuedRefreshToken issued = service.CreateRefreshToken();

        issued.TokenHash.Should().Be(TokenService.HashRefreshToken(issued.Token));
        issued.TokenHash.Should().NotBe(issued.Token);
    }

    [Fact]
    public void CreateRefreshToken_CalledTwice_ReturnsDifferentRandomTokens()
    {
        IClock clock = Substitute.For<IClock>();
        clock.UtcNow.Returns(FixedNow);
        var service = new TokenService(new TestOptionsMonitor<JwtOptions>(new JwtOptions { SigningKey = SigningKey }), clock, NullLogger<TokenService>.Instance);

        IssuedRefreshToken first = service.CreateRefreshToken();
        IssuedRefreshToken second = service.CreateRefreshToken();

        first.Token.Should().NotBe(second.Token);
        first.Token.Should().HaveLength(43); // 32 random bytes as base64url, no padding
    }

    [Fact]
    public void HashRefreshToken_SameInput_ReturnsSame64CharacterHex()
    {
        const string token = "some-refresh-token";

        string first = TokenService.HashRefreshToken(token);
        string second = TokenService.HashRefreshToken(token);

        first.Should().Be(second);
        first.Should().HaveLength(64).And.MatchRegex("^[0-9A-F]{64}$"); // SHA-256, upper-case hex
    }
}
