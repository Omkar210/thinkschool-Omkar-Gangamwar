using System.Security.Claims;
using FluentAssertions;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// QuotePolicies.HasScope: the claim rule behind "can-edit-quotes". These cases used to be
/// checked only through HTTP (about 200 ms each); here each takes about a millisecond.
/// </summary>
public class QuotePoliciesTests
{
    [Theory]
    [InlineData("scope", "quotes.write", true)]                  // our own tokens
    [InlineData("scp", "quotes.write", true)]                    // Entra's claim name
    [InlineData("scp", "access_as_user quotes.write", true)]     // several scopes in one value
    [InlineData("scp", "quotes.write  access_as_user ", true)]   // extra spaces are ignored
    [InlineData("scp", "access_as_user", false)]
    [InlineData("scp", "Quotes.Write", false)]                   // case-sensitive
    [InlineData("scp", "quotes.writer", false)]                  // no prefix matching
    [InlineData("scp", "access_as_user,quotes.write", false)]    // separator is a space
    [InlineData("roles", "quotes.write", false)]                 // app roles are not scopes
    [InlineData("scp", "", false)]
    public void HasScope_GivenOneClaim_ReturnsWhetherWriteScopeIsGranted(string claimType, string claimValue, bool expected)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim(claimType, claimValue)], "Bearer"));

        bool hasScope = QuotePolicies.HasScope(user, QuotePolicies.WriteScope);

        hasScope.Should().Be(expected);
    }

    [Fact]
    public void HasScope_ScopeInSecondOfTwoScopeClaims_ReturnsTrue()
    {
        // A token can carry scopes as a JSON array, which becomes one claim per scope.
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("scope", "quotes.read"), new Claim("scope", "quotes.write")], "Bearer"));

        bool hasScope = QuotePolicies.HasScope(user, QuotePolicies.WriteScope);

        hasScope.Should().BeTrue();
    }

    [Fact]
    public void HasScope_UserWithNoClaims_ReturnsFalse()
    {
        var anonymous = new ClaimsPrincipal(new ClaimsIdentity());

        bool hasScope = QuotePolicies.HasScope(anonymous, QuotePolicies.WriteScope);

        hasScope.Should().BeFalse();
    }
}
