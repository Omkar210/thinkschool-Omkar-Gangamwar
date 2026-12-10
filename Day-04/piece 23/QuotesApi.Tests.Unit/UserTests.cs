using FluentAssertions;
using QuotesApi.Models;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// Email normalization decides whether "Alice@x.com" and "alice@x.com " are one account, both
/// for the unique index and for login lookups.
/// </summary>
public class UserTests
{
    [Theory]
    [InlineData("alice@example.com", "alice@example.com")]
    [InlineData("Alice@Example.COM", "alice@example.com")]
    [InlineData("  alice@example.com\t", "alice@example.com")]
    [InlineData("ÄLICE@example.com", "älice@example.com")] // invariant culture, not the machine's
    public void NormalizeEmail_GivenEmail_TrimsAndLowerCases(string email, string expected)
    {
        string normalized = User.NormalizeEmail(email);

        normalized.Should().Be(expected);
    }

    [Fact]
    public void Constructor_MixedCaseEmail_StoresTheNormalizedEmail()
    {
        var user = new User("  Alice@Example.com ", "hash");

        user.Email.Should().Be("alice@example.com");
        user.PasswordHash.Should().Be("hash");
    }
}
