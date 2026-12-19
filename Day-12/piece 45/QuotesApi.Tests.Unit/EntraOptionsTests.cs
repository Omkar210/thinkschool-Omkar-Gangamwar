using FluentAssertions;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// EntraOptions: which issuers and audiences the Entra scheme trusts, and which tokens the
/// BearerSelector sends to it.
/// </summary>
public class EntraOptionsTests
{
    private const string TenantId = "11111111-2222-3333-4444-555555555555";
    private const string ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";

    [Theory]
    [InlineData("https://login.microsoftonline.com/" + TenantId + "/v2.0", true)] // v2 token
    [InlineData("https://sts.windows.net/" + TenantId + "/", true)]               // v1 token
    [InlineData("https://login.microsoftonline.com/" + TenantId + "/v2.0/", false)] // exact match only
    [InlineData("https://login.microsoftonline.com/99999999-0000-0000-0000-000000000000/v2.0", false)] // other tenant
    [InlineData("QuotesApi", false)] // our own tokens
    [InlineData(null, false)]
    public void IsEntraIssuer_GivenIssuer_ReturnsTrueOnlyForThisTenant(string? issuer, bool expected)
    {
        var options = new EntraOptions { TenantId = TenantId, ClientId = ClientId, AppIdUri = "api://" + ClientId };

        bool isEntra = options.IsEntraIssuer(issuer);

        isEntra.Should().Be(expected);
    }

    [Fact]
    public void ValidAudiences_Always_AreClientIdForV2AndAppIdUriForV1()
    {
        var options = new EntraOptions { TenantId = TenantId, ClientId = ClientId, AppIdUri = "api://" + ClientId };

        string[] audiences = options.ValidAudiences;

        audiences.Should().BeEquivalentTo(ClientId, "api://" + ClientId);
    }

    [Fact]
    public void Authority_ForTenant_IsTheV2Endpoint()
    {
        var options = new EntraOptions { TenantId = TenantId };

        string authority = options.Authority;

        authority.Should().Be("https://login.microsoftonline.com/" + TenantId + "/v2.0");
    }
}
