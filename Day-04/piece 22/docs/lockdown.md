# Lock down the API end-to-end (Day-03/piece 16)

Pieces 12–15 built the parts. This piece checks they cover **the whole API**, closes the gap
that was left (collections), and makes CI prove it on every push.

## Requirements → where they are

| Requirement | Where | Proved by |
|---|---|---|
| Self-issued JWT (internal) + Entra JWT (SPA), dual scheme | `AuthServiceExtensions`: `BearerSelector` policy scheme → `Bearer` / `Entra` (piece 14) | `EntraAuthTests`, matrix runs every case with **both** issuers |
| Refresh-token rotation with reuse detection | `AuthService.RefreshAsync` (piece 13) | `RefreshTokenTests`, `SecurityMatrixTests.ReusedRefreshToken_…` |
| Policies on every mutating endpoint | `.RequireAuthorization(policy)` on each, ownership via `IAuthorizationService` | `SecurityMatrixTests` (matrix + guard) |
| Tests: 401 anonymous, 403 wrong policy, 2xx right policy, 401 expired, 401 revoked chain | `QuotesApi.Tests/SecurityMatrixTests.cs` | 35 cases, below |
| CI runs the integration tests | `.github/workflows/day3-piece16-quotes-api.yml` | CI run on the PR |

## What changed in this piece

Before this piece, the **collection endpoints had no authorization at all**, and
`POST /api/collections` took `ownerId` from the request body, so anyone could create collections
in someone else's name.

| Endpoint | Scope policy | Ownership policy | Before |
|---|---|---|---|
| `POST /api/quotes` | `can-edit-quotes` | – (creator becomes owner) | same (piece 15) |
| `DELETE /api/quotes/{id}` | `can-edit-quotes` | `can-delete-own-quote` | same (piece 15) |
| `POST /api/collections` | `can-edit-collections` | – (creator becomes owner, **from the token**) | open, owner from body |
| `POST /api/collections/{id}/items` | `can-edit-collections` | `can-change-own-collection` | open |
| `DELETE /api/collections/{id}/items/{quoteId}` | `can-edit-collections` | `can-change-own-collection` | open |
| `POST /api/auth/login`, `/refresh`, `/logout` | anonymous **on purpose**: this is where tokens come from | – | same |

`GET` endpoints stay public (read-only).

- **One rule for every owned thing.** `Quote` and `Collection` both implement `IOwnedResource`,
  so one `ResourceOwnerRequirement` with one `ResourceOwnerAuthorizationHandler` (DI-resolved,
  logs refusals as Warning 4002) protects both. It replaces piece 15's quote-only requirement.
- **A separate name for the same rule.** `can-edit-collections` has the same rule as
  `can-edit-quotes` today (scope `quotes.write`). Keeping its own name means collections can get
  their own scope later by changing one line in `Program.cs`, not every endpoint.
- **`CreateCollectionRequest` no longer has `OwnerId`.** Clients that still send it aren't
  broken; the JSON property is ignored.

## The tests (`SecurityMatrixTests`)

Every mutating endpoint × both issuers (own login token, Entra token):

| Case | Expected | Cases |
|---|---|---|
| `Anonymous_Gets401` | 401 | 5 endpoints |
| `OwnerWithoutWriteScope_Gets403`: the right person, token lacks `quotes.write` | 403 | 5 × 2 issuers |
| `SomeoneElse_WithWriteScope_Gets403`: valid scope, not their quote/collection | 403 | 3 owned endpoints × 2 |
| `OwnerWithWriteScope_Succeeds` | 201 / 200 / 204 | 5 × 2 |
| `ExpiredOwnToken_Gets401` (minted by the real `TokenService` an hour ago) | 401 | 1 |
| `ExpiredEntraToken_Gets401` | 401 | 1 |
| `ReusedRefreshToken_RevokesTheWholeChain_LatestTokenThenGets401` | 401, 401 | 1 |
| `EveryMutatingEndpoint_RequiresANamedPolicy_ExceptTheTokenEndpoints` | guard | 1 |

**The guard test** reads the endpoints the running app actually registered
(`EndpointDataSource`). It fails if any POST/PUT/PATCH/DELETE has no named policy, or if
`/api/auth` stops being explicitly anonymous. It also fails if the list of mutating endpoints
differs from the matrix's list. So a new endpoint added later can't ship open or untested
without CI going red.

**Tests first:** before the collection changes, 20 of the 35 matrix cases failed. That was every
collection case plus the guard, which reported exactly the three open collection endpoints. The
15 quote cases already passed thanks to piece 15.

**Mutation checks** (each change reverted afterwards):

| Change made to the code | Result |
|---|---|
| Remove `.RequireAuthorization(...)` from `POST /api/collections` | 4 failures: anonymous, no-scope ×2, guard |
| Remove the ownership check from `DELETE /api/collections/{id}/items/{quoteId}` | 2 failures: someone-else ×2 issuers |

**Totals:** `dotnet test QuotesApi.slnx` passes **112/112** (19 domain, 93 API), in Debug and in
Release (the CI configuration).

## CI

`.github/workflows/day3-piece16-quotes-api.yml` runs on pushes and PRs that touch
`Day-03/piece 16/**`. It does restore, Release build, and `dotnet test`, and uploads the `.trx`
results.
- It needs no secrets: every test host makes its own random JWT signing key and fake Entra key,
  plus a temporary SQLite file.
- It checks out with plain `git init --object-format=sha256`, because `actions/checkout` can't
  fetch this SHA-256 repository (the same workaround as the Day 1 workflow).

## Known gaps (what would break this)

- **A revoked refresh chain doesn't revoke access tokens already issued.** They are stateless
  JWTs and stay valid until they expire (up to 15 minutes). Revocation only stops *new* tokens.
- **`GET /api/collections/{id}` is public and returns `ownerId`.** That used to be free text from
  the client. It is now the real owner id, which for Entra users contains the tenant id and the
  user's object id: pseudonymous, but not something to publish. I left the response contract
  unchanged and flagged it for review.
- **Entra users can't write until the app registration exposes `quotes.write`.** Every write
  from a real Entra token gets 403 today (see piece 15).
- **Quotes created before owners were recorded can't be deleted**, because there is no admin
  policy.
- **Legacy collections** keep whatever `ownerId` text they were created with, and nobody's token
  matches it, so nobody can change their items.
