using FluentAssertions;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>JwtOptions.GetSigningKeyBytes: the validator relies on it never throwing.</summary>
public class JwtOptionsTests
{
    [Fact]
    public void GetSigningKeyBytes_ValidBase64_ReturnsTheBytes()
    {
        byte[] key = [1, 2, 3, 4];
        var options = new JwtOptions { SigningKey = Convert.ToBase64String(key) };

        byte[] bytes = options.GetSigningKeyBytes();

        bytes.Should().Equal(key);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not base64!")]
    [InlineData("abc")] // wrong length for base64
    public void GetSigningKeyBytes_MissingOrInvalidKey_ReturnsEmptyInsteadOfThrowing(string signingKey)
    {
        var options = new JwtOptions { SigningKey = signingKey };

        byte[] bytes = options.GetSigningKeyBytes();

        bytes.Should().BeEmpty();
    }
}
