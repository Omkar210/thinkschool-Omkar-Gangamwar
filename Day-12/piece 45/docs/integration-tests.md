# Integration tests with WebApplicationFactory (Day-03/piece 19)

> **In piece 20 the database part below is replaced:** the API and its integration tests now use
> real SQL Server 2022 via Testcontainers, not in-memory SQLite. See
> `sql-server-testcontainers.md`. The rest (isolation, endpoint coverage, ProblemDetails) still
> applies.

`QuotesApi.Tests.Integration` (renamed from `QuotesApi.Tests`, to sit beside
`QuotesApi.Tests.Unit`) boots the **real** app with `WebApplicationFactory<Program>`: routing,
DI, middleware, authentication, policies, EF Core and migrations, all in memory and without a
network.

## The test host (`QuotesApiFactory`)

Only these things are replaced. Everything else is production code.

| Replaced | How | Why |
|---|---|---|
| **The DbContext's database** | `ConfigureTestServices` → `services.ConfigureDbContext<QuotesDbContext>(o => o.UseSqlite(inMemory))` | a private **in-memory SQLite** database per test host, instead of `quotes.db` |
| `IClock` | `RemoveAll<IClock>()` + the test's `FakeClock` / `SystemClock` | deterministic times |
| JWT signing key | `UseSetting("Jwt:SigningKey", random)` | a fresh secret per host; no secret in the repo |
| Entra settings + metadata | fake tenant/client ids; `JwtBearerOptions.Configuration = FakeEntra.CreateMetadata()` | no call to `login.microsoftonline.com` |

**Why `ConfigureDbContext` and not remove-and-re-add?** It adds to the app's own
`AddDbContext` registration. The second `UseSqlite` replaces only the connection string, so
anything else a test adds the same way still applies, for example the cancellation test's
interceptor.

**Why a *named, shared-cache* in-memory database** (`Data Source=quotes-tests-{guid};Mode=Memory;Cache=Shared`)?
- **An in-memory SQLite database is deleted when its last connection closes.** The factory
  keeps one connection open for the host's lifetime, and closes it in `Dispose`, which throws
  the database away.
- **One shared connection isn't safe when two requests run at once,** which the cancellation
  and concurrency tests do. With a named shared-cache database, every DbContext opens its own
  connection to the same in-memory database.
- **The GUID in the name** means no other test host can see it.

## Isolation: a fresh database and HttpClient per test

- xUnit creates a **new instance of the test class for every test**, and every class creates its
  own `QuotesApiFactory`, so every test gets its own host and its own empty database. There are no
  `IClassFixture`s and no static state.
- Each test calls `CreateClient()` / `CreateAuthenticatedClient()` itself.
- **It is proven, not assumed** (`DatabaseTests`):
  - `TwoTestHostsAtTheSameTime_DoNotSeeEachOthersData`: deterministic, because both hosts are
    alive together.
  - `EachTest_StartsWithAnEmptyDatabase_A` / `_B`: each creates one quote and expects exactly one,
    so whichever ran second would fail if state leaked.

## What the tests cover (91 integration cases)

| Endpoint | Success | Failure | Auth with/without token |
|---|---|---|---|
| `GET /api/quotes` | `EndpointTests.ListQuotes_EmptyDatabase…`, `…SecondPageOfTwo…` | `…InvalidPaging_Returns400ValidationProblemDetails` | public |
| `GET /api/quotes/{id}` | `EndpointTests.GetQuote_Existing…` | `…GetQuote_Missing_Returns404` | public |
| `POST /api/quotes` | `EndpointTests.CreateQuote_Valid…` (Location resolves) | `…InvalidFields…ProblemDetails`, `…MalformedJson…ProblemDetails`, `QuoteEndpointTests` (length limits) | `SecurityMatrixTests` (401 / 403 / 201, both issuers) |
| `DELETE /api/quotes/{id}` | matrix `OwnerWithWriteScope_Succeeds` | `AuthorizationPolicyTests.DeleteMissingQuote_Returns404`, legacy owner 403 | matrix (401 / 403 + nothing changed) |
| `POST /api/collections` | `EndpointTests.CreateThenGetCollection…` | `…NameTooShort_Returns400ValidationProblemDetails` | matrix |
| `GET /api/collections/{id}` | `EndpointTests.CreateThenGetCollection…` | `…GetCollection_Missing_Returns404ProblemDetails` | public |
| `POST /api/collections/{id}/items` | `EndpointTests.AddItem_Valid…` (fake-clock time stored) | `…QuoteDoesNotExist_Returns404ProblemDetails`, `…SameQuoteTwice_Returns400ProblemDetails` | matrix |
| `DELETE /api/collections/{id}/items/{quoteId}` | `CollectionRemoveItemEndpointTests` | `…QuoteNotInCollection_Returns404` | matrix |
| `POST /api/auth/login` | `AuthTests.Login_ValidCredentials…` | wrong password / unknown email 401, missing fields 400 | anonymous by design |
| `POST /api/auth/refresh` | `RefreshTokenTests.Refresh_ValidToken…` | reuse → family revoked, expired, unknown 401, missing 400 | anonymous by design |
| `POST /api/auth/logout` | `RefreshTokenTests.Logout_RevokesTheToken…` | unknown token → 204 | anonymous by design |

**ProblemDetails:** `EndpointTests.AssertProblemDetailsAsync` checks:
- the `application/problem+json` media type
- a JSON `status` equal to the HTTP status
- a `title`
- `errors` for validation problems, and `traceId` where the middleware adds it

**Migrations** (`DatabaseTests`):
- **Applied:** after the app's own startup, the applied migrations equal *all* migrations, with
  none pending.
- **Tables exist:** checked with a raw `sqlite_master` query, which shows what really exists
  rather than what EF Core believes exists.
- **Right database:** the DbContext is the in-memory one, not a file.

New in this piece: `EndpointTests` (14) and `DatabaseTests` (6).

## Results

- `dotnet test QuotesApi.slnx -c Release`: **255/255 pass** (164 unit + 91 integration), in
  21.4 s including both projects.
- No `.db` file is created anywhere.
- CI: `.github/workflows/day3-piece19-quotes-api.yml`.

**Mutation checks** (each change reverted afterwards):

| Change made to the code | Failures |
|---|---|
| `ApplyMigrationsAsync` removed from `Program.cs` | 15 (migration, table and every DB-backed endpoint test) |
| Every test host uses one fixed database name | 4, incl. both isolation checks and the two-host test |
| DbContext override removed (app falls back to `quotes.db`) | 7, incl. "in-memory, not a file" |
| Middleware sends errors as `application/json` | 3 ProblemDetails checks |

## Known limits / findings

- **`GET`/`DELETE /api/quotes/{id}` answer 404 with an empty body** (`Results.NotFound()`), while
  the collection endpoints answer 404 with ProblemDetails. The tests record current behaviour;
  making it consistent (`Results.Problem(...)`) would change the API contract and is left for
  review.
- **SQLite in memory is the same engine as production** (this API runs on SQLite), so EF Core's
  SQL translation is really tested. If production moved to SQL Server or Postgres, that is where
  Testcontainers (the next piece) would matter.
- The ratio moved from 69.8 / 30.2 to 64 / 36, because this piece adds integration tests on
  purpose. All of them test wiring: endpoints, ProblemDetails, migrations and isolation.
