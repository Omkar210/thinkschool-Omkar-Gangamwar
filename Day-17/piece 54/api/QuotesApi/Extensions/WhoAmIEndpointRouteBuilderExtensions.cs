namespace QuotesApi.Extensions;

/// <summary>
/// GET /api/whoami: which identity did the caller's token prove? Used to show that requests
/// from the website arrive with the proxy's Managed Identity token. It needs a valid token and
/// returns only identifiers, never the token.
/// </summary>
public static class WhoAmIEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapWhoAmIEndpoint(this IEndpointRouteBuilder app)
    {
        app.MapGet("/api/whoami", (HttpContext context) => Results.Ok(new
        {
            issuer = context.User.FindFirst("iss")?.Value,
            audience = context.User.FindFirst("aud")?.Value,
            // v2 tokens name the calling application "azp", v1 tokens "appid".
            callerAppId = context.User.FindFirst("azp")?.Value ?? context.User.FindFirst("appid")?.Value,
            callerObjectId = context.User.FindFirst("oid")?.Value,
            tokenType = context.User.FindFirst("idtyp")?.Value
        }))
        .RequireAuthorization();

        return app;
    }
}
