using Microsoft.IdentityModel.JsonWebTokens;

namespace QuotesApi.Auth;

/// <summary>
/// Decides which bearer scheme validates a request, from its Authorization header alone.
/// Used by the "BearerSelector" policy scheme (see AuthServiceExtensions).
///
/// Nothing is trusted here: the token is only decoded, not verified. That is safe because the
/// chosen scheme then validates everything (signature, issuer, audience, expiry). A forged "iss"
/// only chooses which checks the token has to pass.
/// </summary>
public static class BearerSchemeSelector
{
    private const string BearerPrefix = "Bearer ";

    /// <returns><paramref name="entraScheme"/> for a token issued by this Entra tenant, otherwise <paramref name="localScheme"/>.</returns>
    public static string Select(string? authorizationHeader, EntraOptions entra, string localScheme, string entraScheme)
    {
        if (authorizationHeader is null || !authorizationHeader.StartsWith(BearerPrefix, StringComparison.OrdinalIgnoreCase))
            return localScheme; // no bearer token: the local scheme reports "not authenticated"

        string token = authorizationHeader[BearerPrefix.Length..].Trim();
        var handler = new JsonWebTokenHandler();
        if (!handler.CanReadToken(token))
            return localScheme; // not a JWT at all: the local scheme rejects it with 401

        string issuer;
        try
        {
            issuer = handler.ReadJsonWebToken(token).Issuer;
        }
        catch (ArgumentException)
        {
            // Looks like a JWT (three dot-separated parts) but the parts don't decode.
            // Not swallowed: the local scheme rejects the same token and logs why.
            return localScheme;
        }

        return entra.IsEntraIssuer(issuer) ? entraScheme : localScheme;
    }
}
