using System.Security.Claims;
using FluentAssertions;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>CallerIdentity.GetOwnerId: which id a quote or collection is recorded under.</summary>
public class CallerIdentityTests
{
    [Fact]
    public void GetOwnerId_EntraUser_ReturnsEntraPrefixedTenantAndObjectId()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("tid", "tenant-1"), new Claim("oid", "object-1")], "Bearer"));

        string? ownerId = CallerIdentity.GetOwnerId(user);

        ownerId.Should().Be("entra:tenant-1:object-1");
    }

    [Fact]
    public void GetOwnerId_EntraUserWhoseTokenAlsoHasSub_UsesObjectIdNotSub()
    {
        // Entra's "sub" is different for every app; "oid" is the same person everywhere.
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim("tid", "tenant-1"), new Claim("oid", "object-1"), new Claim("sub", "pairwise-sub")], "Bearer"));

        string? ownerId = CallerIdentity.GetOwnerId(user);

        ownerId.Should().Be("entra:tenant-1:object-1");
    }

    [Fact]
    public void GetOwnerId_LocalUser_ReturnsLocalPrefixedSubject()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("sub", "7")], "Bearer"));

        string? ownerId = CallerIdentity.GetOwnerId(user);

        ownerId.Should().Be("local:7");
    }

    [Theory]
    [InlineData("tid")] // tenant without object id
    [InlineData("oid")] // object id without tenant
    public void GetOwnerId_HalfAnEntraIdentityPlusSub_FallsBackToLocalSubject(string onlyClaim)
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(onlyClaim, "x"), new Claim("sub", "7")], "Bearer"));

        string? ownerId = CallerIdentity.GetOwnerId(user);

        ownerId.Should().Be("local:7");
    }

    [Fact]
    public void GetOwnerId_NoIdentifyingClaims_ReturnsNull()
    {
        var user = new ClaimsPrincipal(new ClaimsIdentity([new Claim("email", "a@example.com")], "Bearer"));

        string? ownerId = CallerIdentity.GetOwnerId(user);

        ownerId.Should().BeNull();
    }
}
