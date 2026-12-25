# Day 17 / piece 54 - Azure Static Web Apps with Managed Identity

Live: https://red-mud-0f0ae8600.8.azurestaticapps.net
Redeploy: `powershell -File infra/deploy.ps1` (needs `az login` and `gh auth login`).

## 1. Brief to the agent

> Deploy the Angular 21 quotes app to Azure Static Web Apps, calling the real Week-1 API (container app `ca-api-zefkplxjinpfo`, resource group `rg-dev`): `GET /api/quotes?page=N&size=N`, `GET /api/quotes/{id}`, `POST /api/quotes`. Auth model: Managed Identity, not a secret. No password or key in the repo or in app settings. Lighthouse 95 or better. Custom domain: I do not own one, so use the azurestaticapps.net address. Verify the live URL, Lighthouse, and that the API receives a managed-identity token.

## 2. Agent output

A browser cannot hold a Managed Identity, and Static Web Apps managed functions do not support one. So the identity lives in a small proxy, linked to the site as its backend:

```
browser -> Static Web App /api/* -> ca-proxy-quotes -(Managed Identity token)-> QuotesApi -(Managed Identity)-> Azure SQL
```

**`quotes-web/public/staticwebapp.config.json`**
```json
{
  "navigationFallback": {
    "rewrite": "/index.html",
    "exclude": ["/api/*", "/*.{js,css,ico,txt,json}"]
  },
  "globalHeaders": {
    "Content-Security-Policy": "default-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; object-src 'none'; base-uri 'self'; frame-ancestors 'none'",
    "X-Content-Type-Options": "nosniff",
    "Referrer-Policy": "strict-origin-when-cross-origin"
  },
  "routes": [
    { "route": "/*.js", "headers": { "Cache-Control": "public, max-age=31536000, immutable" } }
  ]
}
```

**`proxy/QuotesProxy/Program.cs`**
```csharp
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
```

**`api/QuotesApi/Extensions/WhoAmIEndpointRouteBuilderExtensions.cs`**
```csharp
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
```

**`.github/workflows/day17-swa.yml`**
```yaml
# Publishes the Day 17 Angular site to Azure Static Web Apps.
# Azure sign-in uses GitHub's OIDC token, so no secret is stored in this repository.
name: day17-swa

on:
  push:
    branches: [main]
    paths: ["Day-17/piece 54/quotes-web/**", ".github/workflows/day17-swa.yml"]
  workflow_dispatch:

permissions:
  contents: read
  id-token: write

jobs:
  deploy:
    # The repository is mirrored to another organisation, which has no Azure access.
    if: github.repository == 'Omkar210/thinkschool-Omkar-Gangamwar'
    runs-on: ubuntu-latest
    timeout-minutes: 15
    steps:
      # Not actions/checkout: this repository uses SHA-256 object ids (see ci.yml).
      - name: Checkout (SHA-256 repository)
        env:
          TOKEN: ${{ github.token }}
        run: |
          git init --object-format=sha256 .
          git remote add origin "https://github.com/${GITHUB_REPOSITORY}.git"
          AUTH=$(printf 'x-access-token:%s' "$TOKEN" | base64 -w0)
          git -c http.extraheader="AUTHORIZATION: basic $AUTH" fetch --depth=1 origin "$GITHUB_REF"
          git checkout --detach FETCH_HEAD

      - uses: actions/setup-node@v4
        with:
          node-version: 24

      - name: Test and build
        working-directory: Day-17/piece 54/quotes-web
        run: |
          npm ci
          npx ng test --watch=false
          npx ng build

      - uses: azure/login@v2
        with:
          client-id: ${{ vars.AZURE_CLIENT_ID }}
          tenant-id: ${{ vars.AZURE_TENANT_ID }}
          subscription-id: ${{ vars.AZURE_SUBSCRIPTION_ID }}

      - name: Deploy
        working-directory: Day-17/piece 54/quotes-web
        env:
          SWA_NAME: ${{ vars.SWA_NAME }}
        run: |
          token=$(az staticwebapp secrets list -n "$SWA_NAME" --query properties.apiKey -o tsv)
          echo "::add-mask::$token"
          SWA_CLI_DEPLOYMENT_TOKEN="$token" npx --yes @azure/static-web-apps-cli@2 deploy dist/quotes-web/browser --env production
```

Azure resources and identity wiring are in [`infra/deploy.ps1`](infra/deploy.ps1):
- API to SQL: `Authentication=Active Directory Managed Identity`; SQL password login disabled.
- JWT signing key: Key Vault reference, read with the API's identity.
- App registration `quotes-api`: 0 client secrets, 0 certificates.
- GitHub Actions to Azure: federated identity (OIDC).

## 3. Verification log

| Check | Result |
|---|---|
| Live site `/quotes` | 200, list loads; open quote 2; "Add quote" redirects to sign-in; no console errors |
| `GET /api/quotes?page=1&size=5` via the site | 200, `totalCount: 1` |
| `GET /api/whoami` via the site | 200, `callerObjectId` 4fe7282b-89e8-4945-8b96-c2b9fa1f1592 and `callerAppId` d1f4d07b-e936-464d-af5a-8c2f9d955310 = identity `id-proxy-quotes` |
| `GET /api/whoami` direct on the API, no token | 401 |
| `GET /api/whoami` direct on the proxy | 401 (only the Static Web App may call it) |
| `POST /api/quotes` via the site, not signed in | 401 (the identity is not lent to writes) |
| API app settings | SQL string has no password; JWT key is a Key Vault reference |
| Static Web App settings | empty |
| `az sql server ad-only-auth get` | `true` |
| Lighthouse desktop, 3 warm runs | Performance 100, 100, 99; accessibility, best practices, SEO 100 |
| Lighthouse desktop, first run (cold API) | Performance 94 |
| Lighthouse mobile | 99 / 100 / 100 / 100 |
| Unit tests | 89 of 89 |

**Bug caught: the first call to the live API returned 500.** `GET /api/quotes` answered "Backend call failure" after 45.5 s. The proxy, the API and the paused database were all asleep, and Static Web Apps gives up on a backend at 45 s. The app retries 502/503/504 but not 500. A second call took 0.9 s. Fix: the proxy stops waiting at 30 s and answers 503, which the app retries. **The fix is only partial.** Seen on a later cold start, one cold start returned 500, 503, 200, and a later one 500 then three 503s before the API was up: the first request can still pass 45 s while the proxy itself is starting. Keeping one proxy replica warm (`--min-replicas 1`, costs a little) would be the next thing to try.

Also fixed before deploying: the production build inlines critical CSS with an inline `onload` handler, which the Content-Security-Policy would block, so `inlineCritical` is off.

## Screenshots of the live site

**Live list**

![Live list](screenshots/01-quotes-list.png)

**Quote detail**

![Quote detail](screenshots/02-quote-detail.png)

**/quotes/new redirects to sign-in**

![/quotes/new redirects to sign-in](screenshots/03-guard-redirect.png)

**/api/whoami: the caller is the proxy identity**

![/api/whoami: the caller is the proxy identity](screenshots/04-whoami-managed-identity.png)

**Lighthouse desktop, warm run**

![Lighthouse desktop, warm run](screenshots/05-lighthouse-desktop.png)

**Lighthouse mobile**

![Lighthouse mobile](screenshots/06-lighthouse-mobile.png)

**Unknown URL (this page is unstyled)**

![Unknown URL (this page is unstyled)](screenshots/07-not-found.png)

**Invalid quote id**

![Invalid quote id](screenshots/08-invalid-id.png)

**Missing quote, 404**

![Missing quote, 404](screenshots/09-missing-quote.png)

**List at 600 px**

![List at 600 px](screenshots/10-narrow-list.png)

**Detail at 600 px**

![Detail at 600 px](screenshots/11-narrow-detail.png)

## Not done or not proven
- No custom domain.
- The "Page not found" screen has no page styling.
- Sign-in and adding a quote do not work on the live site: users exist only in Development.
- The `X-Authorization` path (writes through the proxy) is therefore untested.
- The first GitHub workflow run failed at Azure login (AADSTS700213): the federated credential used the name-only subject, GitHub sends owner and repository ids too. Fixed; the re-run deployed successfully.
- The Application Insights connection string is still a stored Container App secret.
- The copied Week-1 API reports vulnerable NuGet packages (NU1902, NU1903).

## What breaks if the API changes
- A new read route that needs a user's permission: the proxy sends the identity's token, not the user's, so it gets 403.
- API audience or app registration changes: `Api__Scope` must change too, or reads fail when the API checks the token.
- Response shape of `GET /api/quotes` changes: the store shows an error (piece 53).

## Cost and removal
Static Web Apps Standard about 9 USD/month, registry about 0.17 USD/day. To remove the new parts:
`az staticwebapp delete -g rg-dev -n swa-quotes-zefkplxjinpfo` and `az containerapp delete -g rg-dev -n ca-proxy-quotes`.
