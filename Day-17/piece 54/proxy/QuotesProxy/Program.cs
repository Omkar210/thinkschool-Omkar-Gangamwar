// The linked backend of the Static Web App. The browser calls /api/... on the site, Static Web
// Apps forwards it here, and this service calls QuotesApi.
//
// A browser cannot hold a Managed Identity, so the identity lives here:
//   reads (GET, HEAD)  -> sent with this service's Managed Identity token
//   everything else    -> sent with the signed-in user's own token, or none
// The identity is never lent to writes: /api is reachable by anyone who can open the site.
using System.Net.Http.Headers;
using Azure.Core;
using Azure.Identity;

var builder = WebApplication.CreateBuilder(args);

string apiBaseUrl = builder.Configuration["Api:BaseUrl"]
    ?? throw new InvalidOperationException("Api:BaseUrl is not set.");
string apiScope = builder.Configuration["Api:Scope"]
    ?? throw new InvalidOperationException("Api:Scope is not set.");
string identityClientId = builder.Configuration["AZURE_CLIENT_ID"]
    ?? throw new InvalidOperationException("AZURE_CLIENT_ID is not set.");

// One instance for the whole app: it caches the token and renews it before it expires.
builder.Services.AddSingleton<TokenCredential>(
    new ManagedIdentityCredential(ManagedIdentityId.FromUserAssignedClientId(identityClientId)));

builder.Services
    .AddHttpClient("api", client =>
    {
        client.BaseAddress = new Uri(apiBaseUrl);
        // Static Web Apps gives up on a backend after 45 seconds with a 500, which the app does
        // not retry. A cold API plus a paused database can take that long, so answer first.
        client.Timeout = TimeSpan.FromSeconds(30);
    })
    .ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });

var app = builder.Build();

app.MapGet("/health", () => Results.Ok());

app.Map("/api/{**path}", async (
    HttpContext context,
    IHttpClientFactory clients,
    TokenCredential credential,
    CancellationToken ct) =>
{
    HttpRequest incoming = context.Request;
    // The host is fixed by BaseAddress; only the path and query come from the caller.
    using var outgoing = new HttpRequestMessage(
        new HttpMethod(incoming.Method),
        incoming.Path.ToUriComponent() + incoming.QueryString.ToUriComponent());

    if (HttpMethods.IsGet(incoming.Method) || HttpMethods.IsHead(incoming.Method))
    {
        AccessToken token = await credential.GetTokenAsync(new TokenRequestContext([apiScope]), ct);
        outgoing.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.Token);
    }
    else
    {
        // Static Web Apps replaces the Authorization header on the way to a linked backend,
        // so the app sends the user's token in X-Authorization.
        if (AuthenticationHeaderValue.TryParse(incoming.Headers["X-Authorization"], out var userToken))
        {
            outgoing.Headers.Authorization = userToken;
        }

        outgoing.Content = new StreamContent(incoming.Body);
        if (MediaTypeHeaderValue.TryParse(incoming.ContentType, out var contentType))
        {
            outgoing.Content.Headers.ContentType = contentType;
        }
    }

    HttpResponseMessage answer;
    try
    {
        answer = await clients.CreateClient("api")
            .SendAsync(outgoing, HttpCompletionOption.ResponseHeadersRead, ct);
    }
    catch (TaskCanceledException) when (!ct.IsCancellationRequested)
    {
        // The API is still waking up. 503 tells the app's retry interceptor to try the GET again.
        context.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        return;
    }

    using HttpResponseMessage response = answer;
    context.Response.StatusCode = (int)response.StatusCode;
    context.Response.ContentType = response.Content.Headers.ContentType?.ToString();
    await response.Content.CopyToAsync(context.Response.Body, ct);
});

app.Run();
