# Authorization policies and claims (Day-03/piece 15)

**Authentication** answers *who is calling*: the bearer token is valid, so we know the caller. It
fails with **401**. **Authorization** answers *may they do this*: we know who it is, and the
answer is no. It fails with **403**. Piece 14 only had the first: any valid token could create
quotes and delete anyone's quote.

## The two rules

| Policy | Kind | Rule | Used by |
|---|---|---|---|
| `can-edit-quotes` | claim-based | the token grants the `quotes.write` scope | `POST` and `DELETE /api/quotes` |
| `can-delete-own-quote` | resource-based (custom requirement) | the caller created *this* quote | `DELETE /api/quotes/{id}` |

Endpoints ask for a policy by name and never check roles or claims themselves. If "who may edit
quotes" changes (a new scope, an app role, an admin override), only the policy changes.

### Program.cs

```csharp
builder.Services.AddAuthorizationBuilder()
    .AddPolicy(QuotePolicies.CanEditQuotes, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => QuotePolicies.HasScope(context.User, QuotePolicies.WriteScope)))
    .AddPolicy(QuotePolicies.CanDeleteOwnQuote, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new QuoteOwnerRequirement()));

builder.Services.AddSingleton<IAuthorizationHandler, QuoteOwnerAuthorizationHandler>();
```

### Why not `RequireClaim("scope", "quotes.write")`?

The assignment's one-liner looks right but fails for real tokens, in two ways:

1. **Entra calls the claim `scp`.** Our own tokens use `scope` (the RFC 9068 name). A policy on
   `scope` alone refuses every Entra user.
2. **All granted scopes are one space-separated value**, e.g. `scp: "access_as_user quotes.write"`.
   `RequireClaim` compares the whole value, so a user with `quotes.write` *and anything else* is
   refused.

`QuotePolicies.HasScope` reads both claim names, splits on spaces, and compares exactly (scope
values are case-sensitive). The mutation check below proves the difference: with the literal
`RequireClaim("scope", "quotes.write")` in place, 6 tests fail and every Entra user gets 403.

### The custom requirement: "you can delete your own quotes, not others'"

A claim can't answer this; the answer depends on which quote. So:

- `QuoteOwnerRequirement` is an empty marker (`IAuthorizationRequirement`).
- `QuoteOwnerAuthorizationHandler : AuthorizationHandler<QuoteOwnerRequirement, Quote>` decides it
  for one quote. It is resolved from DI, so it takes services in its constructor (here an
  `ILogger`, so refused attempts are logged as Warning `4002 QuoteDeleteDenied`).
- It calls `context.Succeed` for the owner and otherwise does nothing. It never calls `Fail`, which
  would veto any other handler (for example a future admin rule) that could allow the request.

The DELETE endpoint is **resource-based authorization**:

```csharp
Quote? quote = await repository.GetForUpdateAsync(id, ct);     // 404 if it doesn't exist
if (quote is null) return Results.NotFound();

AuthorizationResult ownership = await authorization.AuthorizeAsync(user, quote, QuotePolicies.CanDeleteOwnQuote);
if (!ownership.Succeeded) return Results.Forbid();             // 403

await repository.DeleteAsync(quote, ct);                       // same tracked entity: 1 SELECT + 1 UPDATE
return Results.NoContent();
```

The policy can't simply be put on the endpoint with `[Authorize(Policy = ...)]`: that runs before
the endpoint, when the quote hasn't been loaded yet. The scope rule *is* put on the endpoint
(`.RequireAuthorization(QuotePolicies.CanEditQuotes)`), so a caller without `quotes.write` never
gets as far as loading the quote.

### Who owns a quote

`Quote.OwnerId` is set once in `Quote.Create`, from the validated token and never from the request
body. `CallerIdentity.GetOwnerId` produces:

| Issuer | Owner id | Why |
|---|---|---|
| Entra ID | `entra:{tid}:{oid}` | `oid` is the user's id in the tenant, the same in v1 and v2 tokens. Entra's `sub` differs per app, so it isn't used. |
| Own JWT | `local:{sub}` | `sub` is the Users table id |

The prefix keeps the two id spaces apart. Our own tokens never contain `tid`/`oid`, and their
claims can't be changed without our signing key, so a local token can't pass as an Entra user.

Migration `AddQuoteOwner` adds a nullable `OwnerId` column (max 100). Quotes created before it
have `NULL`, and `IsOwnedBy` returns false for everyone on them.

## Status codes

| Situation | Status |
|---|---|
| No token / invalid token | 401 |
| Valid token without `quotes.write` | 403 |
| DELETE a quote that doesn't exist | 404 |
| DELETE someone else's quote (or one with no owner) | 403 |
| DELETE your own quote with `quotes.write` | 204 |

## Evidence: real run (2026-12-09)

Real app on `http://localhost:5282`: a fresh SQLite database, the Development user from
`DevUser:*`, and the real Entra app registration from piece 14. The Entra token came from
`az account get-access-token`; its `scp` is only `access_as_user`, because the app registration
doesn't expose `quotes.write` yet.

```text
Applying migration '20261209061711_AddQuoteOwner'.

=== 1. Local login token (scope quotes.write) -> POST /api/quotes
HTTP/1.1 201 Created
Location: /api/quotes/1
{"id":1,"author":"Ada Lovelace","text":"The Analytical Engine weaves algebraic patterns."}

=== 2. Real Entra token (scp = access_as_user only) -> POST /api/quotes
HTTP/1.1 403 Forbidden

=== 3. Real Entra token -> DELETE /api/quotes/1 (the local user's quote)
HTTP/1.1 403 Forbidden

=== 4. Owner (local token) -> DELETE /api/quotes/1
HTTP/1.1 204 No Content
```

Request 2 is the point of this piece. The same Entra token got **201** in piece 14. Now the API
still accepts *who* it is (not 401) but refuses *what* it asks for (403).

## Tests

`dotnet test QuotesApi.slnx`: **76/76 pass** (18 domain, 58 API).

`QuotesApi.Tests/AuthorizationPolicyTests.cs` (16 new). Before the policy code existed, the 10
"refuse" tests failed, and the 6 that passed were cases already true (401, the 201s, owner
delete, 404).

| Test | Proves |
|---|---|
| `NoToken_Returns401_NotForbidden` | authentication failure stays 401 |
| `LocalLoginToken_CarriesWriteScope_CanCreateQuote` | `/api/auth/login` tokens carry `scope: quotes.write` |
| `LocalTokenWithoutScopeClaim_Returns403` | a valid token without the scope is 403 (e.g. a piece 14 token) |
| `EntraTokenWithOnlyAccessAsUser_Returns403` | Entra user without `quotes.write` is 403 |
| `EntraTokenWithWriteAmongSeveralScopes_CanCreateQuote` | `"access_as_user quotes.write"` works (the `RequireClaim` trap) |
| `EntraTokenWithNearMissScope_Returns403` (×3) | `Quotes.Write`, `quotes.writer`, comma-separated: all refused |
| `Owner_CanDeleteOwnQuote` | 204 |
| `AnotherLocalUser_CannotDeleteTheQuote_Returns403AndLogsIt` | 403, quote still there, Warning 4002 logged |
| `AnotherEntraUser_CannotDeleteTheQuote_Returns403` | different `oid` = different owner |
| `SameEntraUser_WithV1Token_CanDeleteQuoteCreatedWithV2Token` | ownership follows the person, not the token format |
| `EntraUser_CannotDeleteLocalUsersQuote_Returns403` | issuers don't share owners |
| `Owner_WithoutWriteScope_Returns403` | both rules apply to DELETE |
| `DeleteMissingQuote_Returns404` | 404 before ownership |
| `QuoteCreatedBeforeOwnersExisted_CannotBeDeletedByAnyone_Returns403` | no owner = nobody's |

Domain (`QuoteTests`, 6 new): the owner is recorded and compared exactly; a missing or too-long
owner throws; `OwnerId` has no setter.

### Mutation checks

| Change made to the code | Result |
|---|---|
| Policy = `RequireClaim("scope", "quotes.write")` (the assignment's literal line) | 6 API tests fail: every Entra token gets 403 |
| Owner handler always succeeds | 4 tests fail: every "someone else deletes" case |

## Limits / what would break this

- **Entra users can't write until the app registration exposes `quotes.write`**: under *Expose an
  API → Add a scope* `quotes.write`, and pre-authorize the Azure CLI for it. Until then every
  Entra user gets 403 on writes (request 2 above).
- **Tokens issued before this deploy have no `scope`.** A piece 14 access token is still
  valid for up to 15 minutes and gets 403 on writes until the caller logs in again (or refreshes).
- **Nobody can delete quotes created before owners existed.** There is no admin policy yet. One
  would be a second handler for the same requirement (e.g. role `Quotes.Admin`), which is why the
  owner handler never calls `Fail`.
- **App-only Entra tokens** (client credentials) carry `roles`, not `scp`, so they always get
  403 on writes.
- **Ownership is tied to Entra's `oid`.** If a user is deleted and re-created in the tenant, they
  get a new `oid` and lose their quotes.
- **Collections are not covered.** The collection endpoints are unchanged and still need no
  token.
- **404 is checked before ownership**, so a caller can tell whether a quote id exists. That's
  acceptable here because `GET /api/quotes/{id}` is public anyway.
