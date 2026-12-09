using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Stands in for Entra ID in tests. Real Entra signs tokens with RSA keys it publishes at
/// https://login.microsoftonline.com/{tenant}/v2.0/.well-known/openid-configuration.
/// Tests can't (and shouldn't) call the internet, so the factory hands the API this
/// metadata instead: same issuer format, but signed with a key only the tests hold.
/// </summary>
public static class FakeEntra
{
    // Made-up GUIDs: they only have to look like a real tenant and app registration.
    public const string TenantId = "11111111-2222-3333-4444-555555555555";
    public const string ClientId = "aaaaaaaa-bbbb-cccc-dddd-eeeeeeeeeeee";
    public const string AppIdUri = "api://" + ClientId;

    /// <summary>Issuer of v2.0 access tokens (the app manifest has requestedAccessTokenVersion = 2).</summary>
    public const string IssuerV2 = "https://login.microsoftonline.com/" + TenantId + "/v2.0";

    /// <summary>Issuer of v1.0 access tokens (the default for a new app registration).</summary>
    public const string IssuerV1 = "https://sts.windows.net/" + TenantId + "/";

    /// <summary>A SPA user who consented to both scopes the API exposes.</summary>
    public const string DefaultScopes = "access_as_user quotes.write";

    /// <summary>Entra's id for a user ("oid"): the same for this user in every app of the tenant.</summary>
    public const string DefaultObjectId = "99999999-8888-7777-6666-555555555555";

    /// <summary>The "real" Entra key: the API trusts it because it is in the metadata.</summary>
    public static readonly RsaSecurityKey SigningKey = new(RSA.Create(2048)) { KeyId = "fake-entra-key-1" };

    /// <summary>What the API would download from Entra's well-known endpoint.</summary>
    public static OpenIdConnectConfiguration CreateMetadata()
    {
        var metadata = new OpenIdConnectConfiguration { Issuer = IssuerV2 };
        metadata.SigningKeys.Add(SigningKey);
        return metadata;
    }

    /// <summary>
    /// Creates an access token shaped like one from Entra. Each argument defaults to a valid
    /// value, so a test changes only the one thing it is checking.
    /// </summary>
    public static string CreateAccessToken(
        string issuer = IssuerV2,
        string audience = ClientId,
        DateTime? expiresUtc = null,
        SecurityKey? signingKey = null,
        string scopes = DefaultScopes,
        string objectId = DefaultObjectId)
    {
        SecurityKey key = signingKey ?? SigningKey;
        string algorithm = key is SymmetricSecurityKey ? SecurityAlgorithms.HmacSha256 : SecurityAlgorithms.RsaSha256;
        DateTime expires = expiresUtc ?? DateTime.UtcNow.AddMinutes(60);

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = issuer,
            Audience = audience,
            IssuedAt = expires.AddMinutes(-60),
            NotBefore = expires.AddMinutes(-60),
            Expires = expires,
            SigningCredentials = new SigningCredentials(key, algorithm),
            // A few of the claims a real Entra user token carries.
            Subject = new ClaimsIdentity(
            [
                new Claim("oid", objectId),
                new Claim("tid", TenantId),
                // Entra puts every granted delegated scope in ONE space-separated "scp" claim.
                new Claim("scp", scopes),
                new Claim("name", "Test SPA User")
            ])
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
