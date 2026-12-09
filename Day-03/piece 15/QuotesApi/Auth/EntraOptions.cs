namespace QuotesApi.Auth;

/// <summary>
/// The Entra ID (Azure AD) app registration this API trusts, bound from the "Entra" section.
/// None of these values are secrets (they appear inside every token), but they are specific to
/// your tenant, so set them with user-secrets or environment variables, not in source.
/// </summary>
public sealed class EntraOptions
{
    public const string SectionName = "Entra";

    /// <summary>Directory (tenant) ID from the app registration's Overview page.</summary>
    public string TenantId { get; set; } = "";

    /// <summary>Application (client) ID of the API's app registration.</summary>
    public string ClientId { get; set; } = "";

    /// <summary>Application ID URI from "Expose an API", usually api://{ClientId}.</summary>
    public string AppIdUri { get; set; } = "";

    /// <summary>Where the handler downloads Entra's signing keys from (via /.well-known/openid-configuration).</summary>
    public string Authority => $"https://login.microsoftonline.com/{TenantId}/v2.0";

    /// <summary>
    /// Entra writes a different "iss" depending on the token version, which the app manifest
    /// controls (requestedAccessTokenVersion). New registrations default to v1, so accept both,
    /// but only for this one tenant.
    /// </summary>
    public string[] ValidIssuers =>
    [
        $"https://login.microsoftonline.com/{TenantId}/v2.0",
        $"https://sts.windows.net/{TenantId}/"
    ];

    /// <summary>v2 tokens carry the client ID as "aud"; v1 tokens carry the App ID URI.</summary>
    public string[] ValidAudiences => [ClientId, AppIdUri];

    public bool IsEntraIssuer(string? issuer) => issuer is not null && ValidIssuers.Contains(issuer);
}
