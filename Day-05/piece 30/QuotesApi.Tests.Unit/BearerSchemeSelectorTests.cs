using FluentAssertions;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// Which scheme validates a request, decided from the Authorization header. Every branch:
/// no header, not "Bearer", not a JWT, a JWT that doesn't decode, and the issuers.
/// </summary>
public class BearerSchemeSelectorTests
{
    private const string Local = "Bearer";
    private const string Entra = "Entra";
    private const string TenantId = "11111111-2222-3333-4444-555555555555";

    private static readonly EntraOptions EntraSettings = new()
    {
        TenantId = TenantId, ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee", AppIdUri = "api://x"
    };

    [Theory]
    [InlineData("https://login.microsoftonline.com/" + TenantId + "/v2.0", Entra)] // v2 Entra token
    [InlineData("https://sts.windows.net/" + TenantId + "/", Entra)]               // v1 Entra token
    [InlineData("QuotesApi", Local)]                                               // our own token
    [InlineData("https://login.microsoftonline.com/99999999-0000-0000-0000-000000000000/v2.0", Local)] // other tenant
    public void Select_WellFormedTokenFromIssuer_RoutesByIssuer(string issuer, string expectedScheme)
    {
        // The token's signature doesn't matter here: the selector never verifies it.
        string token = UnsignedTokenFrom(issuer);

        string scheme = BearerSchemeSelector.Select("Bearer " + token, EntraSettings, Local, Entra);

        scheme.Should().Be(expectedScheme);
    }

    [Fact]
    public void Select_LowerCaseBearerPrefix_StillReadsTheToken()
    {
        string token = UnsignedTokenFrom("https://sts.windows.net/" + TenantId + "/");

        string scheme = BearerSchemeSelector.Select("bearer " + token, EntraSettings, Local, Entra);

        scheme.Should().Be(Entra);
    }

    [Theory]
    [InlineData(null)]               // no Authorization header
    [InlineData("")]
    [InlineData("Basic dXNlcjpwdw==")] // another auth type
    [InlineData("Bearer ")]          // prefix, no token
    [InlineData("Bearer not-a-jwt")] // CanReadToken is false
    [InlineData("Bearer a.b.c")]     // three parts that don't decode: ReadJsonWebToken throws
    public void Select_NoUsableBearerToken_FallsBackToLocalScheme(string? header)
    {
        string scheme = BearerSchemeSelector.Select(header, EntraSettings, Local, Entra);

        scheme.Should().Be(Local);
    }

    private static string UnsignedTokenFrom(string issuer)
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Expires = DateTime.UtcNow.AddMinutes(5),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(new byte[32]), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
