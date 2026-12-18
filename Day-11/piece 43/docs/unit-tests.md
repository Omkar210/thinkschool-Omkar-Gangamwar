# Unit tests: xUnit + FluentAssertions + NSubstitute (Day-03/piece 17)

`QuotesApi.Tests.Unit` is the base of the test pyramid: plain C# objects, with no web host, no
database and no network.

- It replaces `QuotesApi.Tests.Domain`, which was already a unit test project. Its two classes
  moved in and were extended.
- It is named `QuotesApi.Tests.Unit` to match the existing `QuotesApi.*` projects. The
  assignment's "Quotes.Tests.Unit" reads as an example name.

| Package | Version | Why |
|---|---|---|
| xUnit | 2.9.3 | same as the integration project |
| FluentAssertions | 7.2.2 | 8.x needs a paid licence for commercial use; 7.x is Apache 2.0 |
| NSubstitute | 6.2.0 | test doubles for `IClock`, `ILogger`, `IOwnedResource`. BSD-3. Chosen over Moq because Moq once shipped code that collected developers' email addresses (SponsorLink, 2023) |

## Two small production refactors, so the logic can be unit-tested

Behaviour is unchanged: all 93 integration tests passed after both refactors, before any unit
test was written.

1. **Settings validators.** The `Jwt` and `Entra` startup checks were anonymous functions
   (`.Validate(o => …)`) inside `AddJwtAuthentication`. They are now `JwtOptionsValidator` and
   `EntraOptionsValidator`, which implement .NET's `IValidateOptions<T>`. They are registered in
   DI with `ValidateOnStart()`, have the same messages as before, and report every broken rule
   at once.
2. **The reuse-detection decision.** The `if` chain in `AuthService.RefreshAsync` became
   `RefreshToken.CheckForRefresh(now)`, which returns `Usable / Reused / Revoked / Expired`.
   `RefreshAsync` now only acts on that answer: it revokes the family, logs the security event,
   or issues new tokens. **The order of the checks is the security rule:** a replaced token
   that comes back is *theft*, even if it has also expired.

`AuthService` itself is still covered by the integration tests. Unit-testing it would mean
mocking `QuotesDbContext`, which is a known anti-pattern: a mocked `DbContext` doesn't behave
like EF Core.

## The tests: one class per production class

| Test class | Production class | Covers |
|---|---|---|
| `QuoteTests` | `Quote` | `Create`: success, trimming, both length limits, trimmed-length boundary, blank author ×3, author too long, blank text ×3, text too long, both invalid, blank owner ×3, owner too long; `IsOwnedBy` ×4; `Delete`; no setters ×3 |
| `CollectionTests` | `Collection` | constructor: every name/owner branch and boundary; `AddItem`, 51st item, duplicate; `RemoveItem`, missing; `IsOwnedBy` ×4 |
| `JwtOptionsValidatorTests` | `JwtOptionsValidator` | valid; blank issuer/audience; missing or non-base64 key; key of 16/31/32/64 bytes; non-positive lifetimes ×4; all wrong → 4 failures |
| `EntraOptionsValidatorTests` | `EntraOptionsValidator` | valid; tenant id `""`/`common`/truncated; client id not a GUID; blank App ID URI; nothing set → 3 failures |
| `RefreshTokenTests` | `RefreshToken` | `CheckForRefresh`: usable, one tick before / exactly at expiry, logged out, reused, **precedence table** (reused beats revoked beats expired); `Revoke` records, and doesn't overwrite the evidence |
| `TokenServiceTests` | `TokenService` (IClock) | clock stubbed at 2026-03-01 10:00 with NSubstitute: `iat`/`nbf` = now, `exp` = now + 15 min, refresh expiry = now + 7 days (UTC); claims incl. `scope`; unique `jti`; only the hash stored; random refresh tokens; SHA-256 hex |
| `QuotePoliciesTests` | `QuotePolicies` | `HasScope`: `scope`/`scp`, several scopes, extra spaces, case, prefix, comma, `roles`, empty, multi-claim, no claims |
| `CallerIdentityTests` | `CallerIdentity` | `entra:{tid}:{oid}`, oid wins over sub, `local:{sub}`, half an Entra identity, nothing → null |
| `EntraOptionsTests` | `EntraOptions` | `IsEntraIssuer` (v1, v2, trailing slash, other tenant, own issuer, null), audiences, authority |
| `ResourceOwnerAuthorizationHandlerTests` | `ResourceOwnerAuthorizationHandler` | owner of a quote / a collection succeeds; non-owner neither succeeds **nor fails** (so other handlers can still allow); Warning 4002 logged (NSubstitute `ILogger`); anonymous; asks the resource with the caller's id (NSubstitute `IOwnedResource`); non-owned resource ignored |

Conventions, as the assignment asks:
- **Names** are `Method_StateUnderTest_ExpectedBehavior`.
- **Every test is Arrange / Act / Assert**, with FluentAssertions.
- **No shared setup**: no constructor arranging state, no `SetUp`. Only constants are shared,
  and each test builds its own objects.
- **`[Theory]` + `[InlineData]`** for the parameterised cases.

**70 test methods → 120 test cases** (a theory runs once per `InlineData` row).

## Results

| | Piece 16 | Piece 17 |
|---|---|---|
| Unit test cases | 19 (17%) | **120 (56%)** |
| Integration test cases | 93 (83%) | 93 (44%) |
| Unit median | 3.9 ms | **0.7 ms** (102 of 120 under 10 ms) |
| All unit tests together | 0.3 s | 0.3 s |

`dotnet test QuotesApi.slnx` passes 213/213.

**Mutation checks** (each change reverted afterwards):

| Change made to the code | Unit tests that failed |
|---|---|
| `CheckForRefresh` checks Revoked before Reused | 3: reused, and both "replaced + …" precedence rows |
| Key length check `<` → `<=` (31/32 off-by-one) | 10: the 32-byte boundary and every test that uses a 32-byte key |
| `HasScope` matches a substring instead of an exact scope | 2: `quotes.writer`, `access_as_user,quotes.write` |

CI: `.github/workflows/day3-piece17-quotes-api.yml` (same SHA-256 checkout as piece 16).

## Not done / next step

- **The ratio is 56 / 44, not the lesson's 70 / 25.** Several integration tests now check
  things the unit tests cover too, for example the near-miss scope cases in
  `AuthorizationPolicyTests`. Removing those duplicates is the next step. They stay for now:
  deleting tests belongs in its own reviewed change.
- **The pagination check on `GET /api/quotes`** (`page`/`size`) is still inline in the endpoint
  and has no unit test.
- **No E2E layer**: nothing is deployed.
