# Rebalancing the test pyramid to ~70 / 30 (Day-03/piece 18)

Goal: move each behaviour's test to the cheapest level that can still catch its bug, without
losing coverage. Two cautions were applied throughout:

1. **The ratio is a warning sign, not a target.** Only unit tests that check real logic were
   added, with no padding. The estimate was ~60 new cases; 44 were worth writing.
2. **Never delete the only check of some wiring.** Every removed integration test has a named
   replacement (listed below and in each test file's header). Seven deliberate bugs then showed
   the coverage held.

## Result

| | Piece 17 | Piece 18 |
|---|---|---|
| Unit cases | 120 (56%) | **164 (69.8%)**, median 1 ms |
| Integration cases | 93 (44%) | **71 (30.2%)** |
| Integration time, summed across tests | 58 s | **43 s** |
| Whole local run incl. build | ~25 s | **~18 s** |
| E2E | 0 | 0 (needs a deployment) |

`dotnet test QuotesApi.slnx`: 235/235 pass.

## 1. Two small extractions (behaviour unchanged; all 213 tests passed after them)

- **`BearerSchemeSelector.Select(header, entra, local, entra)`**: the token-to-scheme decision,
  previously a private method that needed an `HttpContext`. `AuthServiceExtensions` now only
  passes it the header and the settings.
- **`PageQuery.Validate(page, size)`**: the `GET /api/quotes` paging check, previously inline in
  the endpoint. It returns the same error dictionary shape as before.

## 2. Unit tests added (+44 cases)

| Class | Cases | What it pins |
|---|---|---|
| `ExceptionHandlingMiddlewareTests` | 7 | success untouched; DomainException → 400 with field error; unreadable body → its status; concurrency → 409; client disconnect → 499, no body, logged as Information not Error; other cancellation → 500; unexpected → 500 with traceId and **no leaked exception message** |
| `BearerSchemeSelectorTests` | 11 | v1/v2 Entra, own issuer, other tenant, lower-case `bearer`, no header, `Basic`, empty token, not a JWT, undecodable `a.b.c` |
| `PageQueryTests` | 9 | page 1 / size 1 / size 100 / large page valid; page 0 and −1; size 0, 101, −5; both invalid |
| `UserTests` | 5 | email trimmed and lower-cased with the invariant culture; constructor stores it normalized |
| `JwtOptionsTests` | 4 | key bytes decoded; empty / not base64 / bad length → empty array, never an exception |
| `AuthContractsTests` | 3 | `access_token` / `refresh_token` / `expires_in` names; `refresh_token` read; old `ownerId` field ignored |
| `CollectionTests` (+3) | 3 | `Version` goes up on add and remove, and **not** on a refused add (otherwise a false concurrency conflict) |
| `TokenServiceTests` (+2) | 2 | configured lifetimes of 1 and 60 minutes, exact |

## 3. The matrix made stronger before anything was removed

`SecurityMatrixTests` refusal rows now also check that **nothing changed**:
- **Creates:** the number of rows is the same.
- **Deletes and item changes:** the resource reads back identically.

The removed `AnotherLocalUser…` test was the only check that a 403 doesn't delete anyway. This
now covers every owned endpoint and both issuers instead of one case. The "owner without scope"
row runs with our own tokens only: the scope rule is the same for both issuers and is
unit-tested. Entra's `scp` arriving unmapped is still proven by the Entra success rows.

## 4. Integration cases removed (−22), each with its replacement

| Removed | Covered now by |
|---|---|
| `AuthorizationPolicyTests.NoToken_Returns401_NotForbidden` | `SecurityMatrixTests.Anonymous_Gets401` |
| `…LocalLoginToken_CarriesWriteScope_CanCreateQuote` | matrix `OwnerWithWriteScope_Succeeds(local)` + `TokenServiceTests` (scope claim) |
| `…LocalTokenWithoutScopeClaim_Returns403` | matrix `OwnerWithoutWriteScope_Gets403AndChangesNothing` |
| `…EntraTokenWithOnlyAccessAsUser_Returns403` | same rule + `QuotePoliciesTests` |
| `…EntraTokenWithWriteAmongSeveralScopes_CanCreateQuote` | matrix `OwnerWithWriteScope_Succeeds(entra)` (token has `scp: "access_as_user quotes.write"`) |
| `…EntraTokenWithNearMissScope_Returns403` ×3 | `QuotePoliciesTests.HasScope_GivenOneClaim_…` |
| `…Owner_CanDeleteOwnQuote` | matrix `OwnerWithWriteScope_Succeeds(DELETE quote)` |
| `…AnotherLocalUser_CannotDeleteTheQuote_Returns403AndLogsIt` | matrix `SomeoneElse_…_ChangesNothing(local)` + `ResourceOwnerAuthorizationHandlerTests` (Warning 4002) |
| `…AnotherEntraUser_CannotDeleteTheQuote_Returns403` | matrix `SomeoneElse_…_ChangesNothing(entra)` |
| `…Owner_WithoutWriteScope_Returns403` | matrix `OwnerWithoutWriteScope_…(DELETE quote)` |
| `EntraAuthTests.EntraV2Token_ForThisApi_CanCreateQuote` | matrix `OwnerWithWriteScope_Succeeds(entra)` |
| `…OwnJwtToken_StillCreatesQuote_AlongsideEntra` | matrix `OwnerWithWriteScope_Succeeds(local)` |
| `…EntraToken_Expired_Returns401` | matrix `ExpiredEntraToken_Gets401` |
| `…MalformedBearerToken_Returns401("not-a-jwt")`, `("")` | `BearerSchemeSelectorTests` (the `a.b.c` case stays as an integration test) |
| matrix `OwnerWithoutWriteScope_Gets403` × Entra issuer (5) | the local-issuer rows + `QuotePoliciesTests` |

**Kept on purpose (wiring):** the guard test, every success/anonymous/someone-else row for both
issuers, the Entra JwtBearer configuration tests (audience, tenant, forged key, HMAC with
Entra's issuer, v1 token, startup check), refresh rotation against the database, cancellation,
migrations, and the ownership cases only real tokens can show (v1/v2 same person, Entra vs local
owner, quotes from before owners existed, 404 before ownership).

## 5. Proof the coverage held: seven deliberate bugs after the removals

Each change was reverted afterwards (file hashes checked).

| Deliberate bug | Removed test that used to catch it | Caught now by |
|---|---|---|
| Entra `MapInboundClaims = true` (`scp` renamed) | multi-scope Entra token | 13 integration tests |
| `POST /api/quotes` loses its policy | no-token 401, login 201 | 13 integration tests |
| Owner handler always allows | other local/Entra user | 4 unit + 8 integration |
| **DELETE removes the quote *before* checking ownership (still answers 403)** | the "quote still there" check | **2 matrix rows: the new "changes nothing" check** |
| Entra `ValidateLifetime = false` | expired Entra token | `ExpiredEntraToken_Gets401` |
| Selector no longer catches undecodable tokens | malformed tokens | 1 unit + the kept `a.b.c` integration test |
| Refusal no longer logged | `…AndLogsIt` | 1 unit |

The fourth row is caution 2 in action. Deleting `AnotherLocalUser…` without first adding the
"changes nothing" check would have let that bug through: a 403 that deletes the data anyway.

## Not done

- **E2E (the last ~5%)** needs the API deployed (e.g. Azure App Service). Then 3–5 journey tests
  should run against the URL: login → create → delete, an Entra token accepted, refresh rotation.
- CI: `.github/workflows/day3-piece18-quotes-api.yml`, same as pieces 16–17.
