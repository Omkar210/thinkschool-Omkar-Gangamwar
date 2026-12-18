# Entra ID as a second token issuer (Day-03/piece 14)

The Quotes API now accepts two kinds of bearer token on the same endpoints:

| Caller | Token comes from | Signed with | Scheme that validates it |
|---|---|---|---|
| Internal callers | `POST /api/auth/login` (our own issuer, pieces 12–13) | HS256, our secret key | `Bearer` (local) |
| SPA users | Entra ID (`login.microsoftonline.com`) | RS256, Entra's published keys | `Entra` |

A third scheme, `BearerSelector`, is the default. It validates nothing itself. It decodes the
token **without trusting it**, reads the `iss` claim, and forwards to `Entra` if the issuer is our
Entra tenant. Everything else goes to the local scheme. The chosen scheme then checks
everything: signature, issuer, audience and expiry. A token that lies about `iss` only chooses
which checks it has to pass.

## The auth setup (`QuotesApi/Extensions/AuthServiceExtensions.cs`)

```csharp
services.AddAuthentication(BearerSelectorScheme)
    .AddPolicyScheme(BearerSelectorScheme, "Own JWT or Entra ID", options =>
    {
        options.ForwardDefaultSelector = SelectBearerScheme;   // reads "iss", returns a scheme name
    })
    .AddJwtBearer(LocalScheme)    // "Bearer": HS256, key from Jwt:SigningKey (unchanged from piece 13)
    .AddJwtBearer(EntraScheme);   // "Entra"

services.AddOptions<JwtBearerOptions>(EntraScheme)
    .Configure<IOptions<EntraOptions>>((bearer, entraOptions) =>
    {
        EntraOptions entra = entraOptions.Value;

        bearer.Authority = entra.Authority;   // https://login.microsoftonline.com/{tenant}/v2.0
        bearer.MapInboundClaims = false;

        bearer.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuers = entra.ValidIssuers,       // v2 and v1 issuer of *this* tenant only
            ValidateAudience = true,
            ValidAudiences = entra.ValidAudiences,   // client ID (v2) and App ID URI (v1)
            ValidateIssuerSigningKey = true,
            ValidAlgorithms = [SecurityAlgorithms.RsaSha256],
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromSeconds(30)
        };
    });
```

No signing key is configured for Entra. From `Authority`, the handler downloads
`/.well-known/openid-configuration` and Entra's public keys, then caches them. It refreshes them
when Entra rotates its keys.

**Why two issuers and two audiences?** Entra issues v1 or v2 access tokens depending on the app
manifest (`requestedAccessTokenVersion`). New registrations default to v1. `az account
get-access-token` returns whichever version the manifest says.

| Token version | `iss` | `aud` |
|---|---|---|
| v1 (default) | `https://sts.windows.net/{tenant}/` | `api://{client-id}` (the App ID URI) |
| v2 | `https://login.microsoftonline.com/{tenant}/v2.0` | `{client-id}` |

## 1. Register the API in Entra ID (Azure portal)

1. **Microsoft Entra ID → App registrations → New registration.**
   Name `QuotesApi`, *Accounts in this organizational directory only* (single tenant), no
   redirect URI. Click **Register**.
2. On the app's **Overview** page, copy:
   - **Application (client) ID** → `Entra:ClientId`
   - **Directory (tenant) ID** → `Entra:TenantId`
3. **Expose an API → Application ID URI → Add.** Keep the suggested `api://{client-id}` and save.
   This is `Entra:AppIdUri`, and it is the audience of v1 tokens.
4. Still under **Expose an API → Add a scope**: name `access_as_user`, *Admins and users*, fill
   in the display names, **Enabled**. A SPA asks for `api://{client-id}/access_as_user`.
5. To test with the Azure CLI: **Expose an API → Add a client application**, client ID
   `04b07795-8ddb-461a-bbee-02f9e1bf7b46` (Microsoft's own Azure CLI app), and tick the
   `access_as_user` scope. Without this, `az` fails with `AADSTS65001` (consent required).
6. Optional: **Manifest → `requestedAccessTokenVersion`: `2`** to get v2 tokens. The API accepts
   either version.

## 2. Configure and run the API

From `Day-03/piece 14/QuotesApi`. These IDs aren't secrets, but they belong to your tenant, so
they go in user-secrets, not in `appsettings.json`:

```powershell
dotnet user-secrets set "Entra:TenantId" "<directory-tenant-id>"
dotnet user-secrets set "Entra:ClientId" "<application-client-id>"
dotnet user-secrets set "Entra:AppIdUri" "api://<application-client-id>"
```

The `Jwt:SigningKey` and `DevUser:*` secrets from piece 12 are still needed (see
`jwt-auth-curl.md`). Because this project has the same `UserSecretsId` as pieces 12–13, they are
already set if you ran those.

```powershell
dotnet run --launch-profile http
```

The app refuses to start if a tenant ID or client ID is missing or isn't a GUID. The error names
the exact setting.

## 3. Get an Entra token and call the API

Install the Azure CLI (`winget install --id Microsoft.AzureCLI`), then, in a new terminal:

```powershell
az login --tenant <directory-tenant-id> --allow-no-subscriptions
$token = az account get-access-token --resource "api://<application-client-id>" --query accessToken -o tsv
```

Check what's inside before calling (this only decodes the token; it doesn't send it anywhere):

```powershell
$payload = $token.Split('.')[1].Replace('-', '+').Replace('_', '/')
$payload += '=' * ((4 - $payload.Length % 4) % 4)
[Text.Encoding]::UTF8.GetString([Convert]::FromBase64String($payload)) | ConvertFrom-Json | Select-Object iss, aud, scp, name, exp
```

Call the protected endpoint. The JSON body goes in a file, because Windows PowerShell 5.1 strips
the quotes from inline JSON passed to `curl.exe`:

```powershell
'{"author":"Grace Hopper","text":"The most dangerous phrase is: we have always done it this way."}' | Set-Content quote.json
curl.exe -i -X POST http://localhost:5282/api/quotes -H "Authorization: Bearer $token" -H "Content-Type: application/json" --data-binary "@quote.json"
```

Expected: `HTTP/1.1 201 Created` with a `Location: /api/quotes/{id}` header.

### Evidence: real run against Entra ID (2026-12-09)

Tenant and client IDs are shortened to their first 8 characters, and the token isn't shown:
it was a working credential until it expired.

**App registration** (`az ad app show`): single tenant (`AzureADMyOrg`), `requestedAccessTokenVersion: 2`,
scope `access_as_user` enabled, Azure CLI `04b07795-8ddb-461a-bbee-02f9e1bf7b46` pre-authorized.

**Token** from `az account get-access-token --resource api://b6ef0a49-…`, decoded claims:

```text
iss : https://login.microsoftonline.com/8d51d819-…/v2.0
aud : b6ef0a49-…            (the client ID: a v2 token)
scp : access_as_user
ver : 2.0
tid : 8d51d819-…
```

**API** started with `Entra__TenantId`, `Entra__ClientId`, `Entra__AppIdUri` set to that
registration and a random `Jwt__SigningKey`, on `http://localhost:5282`:

```text
### 1. Entra-issued token
$ curl.exe -s -i -X POST http://localhost:5282/api/quotes -H "Authorization: Bearer <entra access token>" -H "Content-Type: application/json" --data-binary "@quote.json"
HTTP/1.1 201 Created
Content-Type: application/json; charset=utf-8
Date: Wed, 09 Dec 2026 05:25:35 GMT
Server: Kestrel
Location: /api/quotes/1
Transfer-Encoding: chunked

{"id":1,"author":"Grace Hopper","text":"The most dangerous phrase is: we have always done it this way."}

### 2. No token
$ curl.exe -s -i -X POST http://localhost:5282/api/quotes -H "Content-Type: application/json" --data-binary "@quote.json"
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Wed, 09 Dec 2026 05:25:35 GMT
Server: Kestrel
WWW-Authenticate: Bearer

### 3. The same Entra token with one character of its signature changed
$ curl.exe -s -i -X POST http://localhost:5282/api/quotes -H "Authorization: Bearer <tampered token>" -H "Content-Type: application/json" --data-binary "@quote.json"
HTTP/1.1 401 Unauthorized
Content-Length: 0
Date: Wed, 09 Dec 2026 05:25:35 GMT
Server: Kestrel
WWW-Authenticate: Bearer error="invalid_token", error_description="The signature is invalid"

### 4. Read it back (public endpoint)
$ curl.exe -s http://localhost:5282/api/quotes/1
{"id":1,"author":"Grace Hopper","text":"The most dangerous phrase is: we have always done it this way."}
```

Request 3 shows the API really verifies Entra's RSA signature with the keys it downloaded from
`login.microsoftonline.com`. A token that only *looks* like an Entra token is refused.

## When it doesn't work

| Symptom | Likely cause |
|---|---|
| `AADSTS65001` from `az` | Step 5 skipped: Azure CLI isn't an authorized client of the API. |
| `AADSTS500011 ... resource principal ... not found` | Step 3 skipped, or `az login` went to a different tenant. |
| `401`, `WWW-Authenticate: ... The audience '...' is invalid` | `Entra:ClientId` / `Entra:AppIdUri` don't match the token's `aud`. |
| `401`, error about the algorithm or signature, for a real Entra token | The token's `iss` doesn't exactly match this tenant, so the selector sent it to the local (HS256) scheme. Compare `Entra:TenantId` with the token's `iss`/`tid`. |
| `401`, `... signature key was not found` | The API couldn't download Entra's keys (no internet / proxy) or the token was forged. |

## Tests (`QuotesApi.Tests/EntraAuthTests.cs`)

The tests never call Entra. `FakeEntra` builds an RSA key and Entra-shaped metadata. The test
factory hands that metadata to the `Entra` scheme with
`services.Configure<JwtBearerOptions>("Entra", o => o.Configuration = ...)`. That replaces only
the key download; the authority, issuers, audiences and algorithm are the production setup.

| Test | Proves |
|---|---|
| `EntraV2Token_ForThisApi_CanCreateQuote` | v2 token (issuer `.../v2.0`, aud = client ID) is accepted → 201 |
| `EntraV1Token_WithAppIdUriAudience_CanCreateQuote` | v1 token (issuer `sts.windows.net`, aud = App ID URI) → 201 |
| `OwnJwtToken_StillCreatesQuote_AlongsideEntra` | Both schemes work side by side |
| `EntraToken_ForAnotherApi_Returns401` | Audience is checked (a Graph token from our tenant is refused) |
| `EntraToken_FromAnotherTenant_Returns401` | Only our tenant is trusted |
| `EntraToken_SignedWithAKeyEntraDoesNotPublish_Returns401` | A forged token with the right `iss`/`aud`/`kid` is refused |
| `TokenClaimingEntraIssuer_ButSignedWithOurHmacKey_Returns401` | Routing on an unverified `iss` can't be abused to pass with our symmetric key |
| `EntraToken_Expired_Returns401` | Lifetime is checked |
| `MalformedBearerToken_Returns401` (×3) | Garbage doesn't crash the selector |
| `MissingEntraTenantId_AppRefusesToStart` | Misconfiguration fails at startup |

Before the Entra code existed, the two "accepted" tests and the startup test failed, and the
rejection tests already passed. With the code in place, all 54 tests pass (12 domain + 42 API).

A mutation check switched off audience and issuer validation in the `Entra` scheme.
`EntraToken_ForAnotherApi_Returns401` failed, as it should. The other-tenant test still passed,
because the selector never sends an unknown tenant's token to `Entra`. The Entra scheme's own
issuer check is therefore a second layer, and no test covers it on its own.

## Limits / what would break this

- **Any app in the tenant that may call this API gets in.** The API checks issuer and audience,
  but not the `scp` (scope) or `roles` claim. An app-only token (client credentials) with this
  audience is also accepted. A real API should require `access_as_user` (or an app role) with an
  authorization policy.
- **Multi-tenant apps** (`common` / `organizations`) would need issuer validation per tenant.
  This setup is single tenant on purpose.
- **First Entra request needs internet access** to download the metadata. Behind a proxy that
  blocks `login.microsoftonline.com`, every Entra token is a 401 (the log says why) while own
  tokens keep working.
- Entra users aren't rows in the `Users` table, so anything that later looks users up by `sub`
  must handle Entra's `oid`/`sub` too.
- Not deployed to Azure App Service in this piece. On App Service, the same three `Entra__*`
  settings go in *Configuration → Application settings*.
