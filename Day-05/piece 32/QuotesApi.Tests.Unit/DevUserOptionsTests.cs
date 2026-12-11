using FluentAssertions;
using QuotesApi.Configuration;

namespace QuotesApi.Tests.Unit;

/// <summary>The optional "DevUser" settings used to seed a login for local development.</summary>
public class DevUserOptionsTests
{
    [Theory]
    [InlineData("  dev@example.com  ", "dev@example.com")]
    [InlineData("dev@example.com\n", "dev@example.com")]
    [InlineData("   ", "")]
    public void Email_IsTrimmedWhenSet(string raw, string expected)
    {
        var options = new DevUserOptions { Email = raw };

        options.Email.Should().Be(expected);
    }

    [Fact]
    public void Email_SetToNull_BecomesEmpty()
    {
        var options = new DevUserOptions { Email = null! };

        options.Email.Should().BeEmpty();
    }

    [Fact]
    public void Password_IsKeptExactly_NotTrimmed()
    {
        // Leading or trailing spaces can be part of a real password.
        var options = new DevUserOptions { Password = " p a s s " };

        options.Password.Should().Be(" p a s s ");
    }

    [Theory]
    [InlineData("dev@example.com", "secret", true)]
    [InlineData("", "secret", false)]
    [InlineData("dev@example.com", "", false)]
    [InlineData("  ", "secret", false)]
    public void IsConfigured_NeedsBothAnEmailAndAPassword(string email, string password, bool expected)
    {
        var options = new DevUserOptions { Email = email, Password = password };

        options.IsConfigured.Should().Be(expected);
    }

    [Fact]
    public void NothingSet_IsNotConfigured()
    {
        new DevUserOptions().IsConfigured.Should().BeFalse();
    }
}
