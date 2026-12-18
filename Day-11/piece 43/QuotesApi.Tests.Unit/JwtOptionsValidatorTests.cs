using FluentAssertions;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>Every rule (and every branch) of the "Jwt" settings check that runs at startup.</summary>
public class JwtOptionsValidatorTests
{
    // 32 bytes (256 bits) as base64: the shortest key HS256 accepts.
    private static readonly string KeyOf32Bytes = Convert.ToBase64String(new byte[32]);

    [Fact]
    public void Validate_AllSettingsValid_Succeeds()
    {
        var options = new JwtOptions { Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = KeyOf32Bytes };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Succeeded.Should().BeTrue();
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankIssuer_FailsWithIssuerMessage(string issuer)
    {
        var options = new JwtOptions { Issuer = issuer, Audience = "QuotesApi", SigningKey = KeyOf32Bytes };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failed.Should().BeTrue();
        result.Failures.Should().ContainSingle().Which.Should().Be("Jwt:Issuer is required.");
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void Validate_BlankAudience_FailsWithAudienceMessage(string audience)
    {
        var options = new JwtOptions { Issuer = "QuotesApi", Audience = audience, SigningKey = KeyOf32Bytes };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().Be("Jwt:Audience is required.");
    }

    [Theory]
    [InlineData("")]                 // not set at all
    [InlineData("not base64 at all!")] // GetSigningKeyBytes() returns [] for invalid base64
    public void Validate_SigningKeyMissingOrNotBase64_FailsWithKeyMessage(string signingKey)
    {
        var options = new JwtOptions { Issuer = "QuotesApi", Audience = "QuotesApi", SigningKey = signingKey };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().StartWith("Jwt:SigningKey must be base64 of at least 32 random bytes");
    }

    [Theory]
    [InlineData(16, false)]
    [InlineData(31, false)] // one byte short of 256 bits
    [InlineData(32, true)]  // exactly the minimum
    [InlineData(64, true)]
    public void Validate_SigningKeyOfGivenLength_PassesOnlyFrom32Bytes(int keyBytes, bool expectedToPass)
    {
        var options = new JwtOptions
        {
            Issuer = "QuotesApi",
            Audience = "QuotesApi",
            SigningKey = Convert.ToBase64String(new byte[keyBytes])
        };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Succeeded.Should().Be(expectedToPass);
    }

    [Theory]
    [InlineData(0, 7)]
    [InlineData(-1, 7)]
    [InlineData(15, 0)]
    [InlineData(15, -7)]
    public void Validate_NonPositiveTokenLifetime_FailsWithLifetimeMessage(int accessTokenMinutes, int refreshTokenDays)
    {
        var options = new JwtOptions
        {
            Issuer = "QuotesApi",
            Audience = "QuotesApi",
            SigningKey = KeyOf32Bytes,
            AccessTokenMinutes = accessTokenMinutes,
            RefreshTokenDays = refreshTokenDays
        };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().ContainSingle().Which.Should().Be("Jwt token lifetimes must be positive.");
    }

    [Fact]
    public void Validate_EverySettingWrong_ReportsEveryProblemAtOnce()
    {
        var options = new JwtOptions { Issuer = "", Audience = "", SigningKey = "", AccessTokenMinutes = 0 };
        var validator = new JwtOptionsValidator();

        ValidateOptionsResult result = validator.Validate(name: null, options);

        result.Failures.Should().HaveCount(4);
    }
}
