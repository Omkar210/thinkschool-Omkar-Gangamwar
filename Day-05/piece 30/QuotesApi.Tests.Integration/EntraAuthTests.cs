using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The API accepts two kinds of bearer token on the same endpoints:
/// our own HS256 tokens (internal callers) and Entra ID RS256 tokens (SPA users).
/// A policy scheme looks at the token's "iss" claim to choose which handler validates it.
/// POST /api/quotes is the protected endpoint used throughout.
///
/// These test the Entra JwtBearer configuration (issuers, audiences, keys, algorithm), which is
/// wiring. Piece 18 removed the cases other tests now cover:
///   EntraV2Token_ForThisApi_CanCreateQuote     -> SecurityMatrixTests.OwnerWithWriteScope_Succeeds(entra), v2 token
///   OwnJwtToken_StillCreatesQuote_AlongsideEntra -> SecurityMatrixTests.OwnerWithWriteScope_Succeeds(local)
///   EntraToken_Expired_Returns401              -> SecurityMatrixTests.ExpiredEntraToken_Gets401
///   MalformedBearerToken_Returns401 "not-a-jwt", "" -> BearerSchemeSelectorTests (each branch);
///                                                 the "a.b.c" case stays here end to end
/// </summary>
public sealed class EntraAuthTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    // ---- Tokens that must be accepted ----

    [Fact]
    public async Task EntraV1Token_WithAppIdUriAudience_CanCreateQuote()
    {
        // A new app registration issues v1 tokens by default (also what
        // "az account get-access-token --resource api://..." returns): different issuer,
        // and the audience is the App ID URI instead of the client ID.
        string token = FakeEntra.CreateAccessToken(issuer: FakeEntra.IssuerV1, audience: FakeEntra.AppIdUri);

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    // ---- Tokens that must be rejected ----

    [Fact]
    public async Task EntraToken_ForAnotherApi_Returns401()
    {
        // A genuine token from our tenant, but issued for Microsoft Graph, not for this API.
        string token = FakeEntra.CreateAccessToken(audience: "https://graph.microsoft.com");

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EntraToken_FromAnotherTenant_Returns401()
    {
        string otherTenantIssuer = "https://login.microsoftonline.com/00000000-0000-0000-0000-000000000099/v2.0";
        string token = FakeEntra.CreateAccessToken(issuer: otherTenantIssuer);

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EntraToken_SignedWithAKeyEntraDoesNotPublish_Returns401()
    {
        // Correct issuer and audience, but forged: signed with an attacker's own RSA key.
        var attackerKey = new RsaSecurityKey(RSA.Create(2048)) { KeyId = FakeEntra.SigningKey.KeyId };
        string token = FakeEntra.CreateAccessToken(signingKey: attackerKey);

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenClaimingEntraIssuer_ButSignedWithOurHmacKey_Returns401()
    {
        // The selector routes on "iss" before anything is verified. This checks that a token
        // can't pick the Entra route and then pass with our own symmetric key: the Entra
        // scheme only trusts Entra's published RSA keys.
        var ourKey = new SymmetricSecurityKey(Convert.FromBase64String(_factory.SigningKeyBase64));
        string token = FakeEntra.CreateAccessToken(signingKey: ourKey);

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task TokenThatLooksLikeAJwtButDoesNotDecode_Returns401NotServerError()
    {
        // "a.b.c" makes the selector's ReadJsonWebToken throw. The unit tests check the selector
        // catches it; this checks the whole pipeline still answers 401, not 500.
        HttpResponseMessage response = await PostQuoteAsync("a.b.c");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- Startup checks ----

    [Fact]
    public void MissingEntraTenantId_AppRefusesToStart()
    {
        using var factory = new QuotesApiFactory(new SystemClock());
        using var misconfigured = factory.WithWebHostBuilder(b => b.UseSetting("Entra:TenantId", ""));

        OptionsValidationException error = Assert.Throws<OptionsValidationException>(() => misconfigured.CreateClient());

        Assert.Contains("Entra:TenantId", error.Message);
    }

    // ---- Helpers ----

    private async Task<HttpResponseMessage> PostQuoteAsync(string bearerToken)
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return await client.PostAsJsonAsync("/api/quotes", new { author = "Grace Hopper", text = "It's easier to ask forgiveness than it is to get permission." });
    }

    public void Dispose() => _factory.Dispose();
}
