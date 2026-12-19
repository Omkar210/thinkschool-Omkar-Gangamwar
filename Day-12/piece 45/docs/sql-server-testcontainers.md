# Real SQL Server in tests and CI with Testcontainers (Day-03/piece 20)

Until piece 19 the API ran on SQLite, and its tests used in-memory SQLite. This piece **moves
the API to SQL Server** (the user's decision: the alternative of supporting both databases would
mean two migration sets kept in sync). The integration tests now run against a **real SQL Server
2022 in Docker**, started by Testcontainers.

Pieces 8–19 are unchanged and still use SQLite.

## What changed in the API

| | Before (SQLite) | Now (SQL Server) |
|---|---|---|
| Provider | `Microsoft.EntityFrameworkCore.Sqlite` | `Microsoft.EntityFrameworkCore.SqlServer` 10.0.0 |
| Connection string | fallback `Data Source=quotes.db` | **required**: it contains a password, so it comes from user-secrets or `ConnectionStrings__Quotes`; startup fails with instructions if it's missing |
| Migrations | 6 SQLite migrations (`TEXT`, `Sqlite:Autoincrement`, a `strftime(...)` SQL step) | one fresh `InitialSqlServer` migration generated from the current model, reviewed: `int` identity keys, `datetime2`, `uniqueidentifier`, `bit`, same indexes and cascades |
| Column sizes | `Author`, `Text` unlimited | `nvarchar(200)` / `nvarchar(1000)` (the same rules as `Quote.Create`); hashes `nvarchar(64)` |
| DateTime read back | `Kind = Unspecified` → JSON without `Z` | marked UTC (see "What SQL Server found") |

**Existing SQLite data is not migrated.** This is a new database. Moving data from an existing
`quotes.db` would need a one-off export/import, which is out of scope.

## The tests

- **`SqlServerContainer`** starts **one** `mcr.microsoft.com/mssql/server:2022-latest` container
  the first time a test needs it (`Lazy<Task<...>>`, so parallel tests share one start). It stops
  the container when the test process exits; Testcontainers' Ryuk helper removes it even after a
  crash.
  - **Not an xUnit `ICollectionFixture`:** that would force every class into one collection, and
    xUnit runs a collection's classes one after another.
- **`QuotesApiFactory`** asks the container for a **new database name per test host**
  (`quotes_tests_{guid}`) and passes it to the app as `ConnectionStrings:Quotes`. The app's own
  startup `MigrateAsync` creates the database and applies the migration. `Dispose` drops it.
  So each test still gets a fresh, empty database, and seeds its own data.
- **Two SQLite assumptions in the tests had to change:**
  - **The cancellation test's interceptor** matched `INSERT INTO "CollectionItems"`. SQL Server
    writes `[CollectionItems]`, so the pause would **never happen** and the test would pass
    without testing anything. It now matches both quoting styles; a mutation check proves it
    matters.
  - **Raw SQL** (`sqlite_master`, unquoted inserts) became `INFORMATION_SCHEMA` and `[bracketed]`
    T-SQL.

### What SQL Server found

`SqlServerBehaviourTests` (4 tests) check behaviour that depends on the engine:

| Test | Behaviour | On SQLite |
|---|---|---|
| `CollectionItemTime_ReadBackFromTheDatabase_KeepsFullPrecisionAndIsMarkedUtc` | `datetime2` keeps 100 ns (`.1234567`), **and** the JSON says it's UTC | no datetime type at all (text) |
| `QuoteAuthorLongerThanTheColumn_IsRejectedByTheDatabaseItself` | 201 characters → error 2628 (truncation) | length silently ignored |
| `EmailsDifferingOnlyInCase_CollideOnTheUniqueIndex` | default collation is case-**insensitive** → error 2601 | binary: both rows stored |
| `EmailLookup_IsCaseInsensitiveOnTheServer` | `Email == "BOB@EXAMPLE.COM"` matches `bob@example.com` | no match |

**A real bug, caught and fixed.** On the first SQL Server run, 94/95 integration tests passed.
The failure was:

```text
Assert.EndsWith() Failure: String end does not match
String:       "2026-04-01T09:00:00.1234567"
Expected end: "Z"
```

- **The cause:** times read back from the database had no time zone, so `GET /api/collections/{id}`
  told clients `09:00`, and a client in India would show 09:00 IST (5½ hours off).
- **Honest note:** this is **not SQL Server-specific**. EF reads every `DateTime` as
  `Unspecified`, and the SQLite pieces had the same bug. It was found because this piece's tests
  read a time back from the database through the API, which none had done before.
- **The fix:** a convention in `QuotesDbContext.ConfigureConventions` marks every
  `DateTime`/`DateTime?` read from the database as UTC. It needs no migration (checked with
  `dotnet ef migrations has-pending-model-changes`).

**A prediction that turned out wrong:** I expected the unique index on `TokenHash` (no max
length) to fail on SQL Server, which can't index `nvarchar(max)`. EF's SQL Server provider
already makes indexed strings `nvarchar(450)`, so it was not a bug. `TokenHash` now has its exact
length (64) anyway.

## Results (local, Docker Desktop 29.6.2)

- **First image pull:** 108 s, once per machine. Docker keeps the image after that.
- **`dotnet test QuotesApi.slnx`:** **259/259 pass** (164 unit + 95 integration on SQL Server),
  159.7 s wall clock, of which about 2½ minutes is the integration project.
- **No SQL Server containers left behind** after the run.

**Mutation checks** (each change reverted afterwards):

| Change made to the code | Caught by |
|---|---|
| UTC converter removed | the datetime test |
| `Author` column back to `nvarchar(max)` in the migration | the truncation test |
| Interceptor matches only SQLite's `"CollectionItems"` | the cancellation test (499 / nothing saved) |
| Every test host uses the same database | `TwoTestHostsAtTheSameTime_DoNotSeeEachOthersData` |

## CI

`.github/workflows/day3-piece20-quotes-api.yml` runs on `ubuntu-latest`, which has Docker:
- A separate `docker pull mcr.microsoft.com/mssql/server:2022-latest` step makes the download time
  visible.
- **GitHub-hosted runners start empty**, so the image is pulled on *every* run. The lesson's
  "subsequent runs cache it" is true on your own machine and on self-hosted runners, not here.
- Testcontainers generates the SQL Server password per run, so no secrets are stored.

## Running the API locally

```powershell
# 1. SQL Server 2022 in Docker (pick your own strong password; it is not stored in the repo)
docker run -d --name quotes-sql -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=<YourStrong!Passw0rd>" -p 1433:1433 mcr.microsoft.com/mssql/server:2022-latest

# 2. From Day-03/piece 20/QuotesApi: the connection string as a user-secret
dotnet user-secrets set "ConnectionStrings:Quotes" "Server=localhost,1433;Database=Quotes;User Id=sa;Password=<YourStrong!Passw0rd>;TrustServerCertificate=True"

# 3. Run (Jwt/Entra/DevUser secrets as in the earlier docs)
dotnet run --launch-profile http
```

The app creates the `Quotes` database and applies the migration at startup.
`TrustServerCertificate=True` is for this local container only, which uses a self-signed
certificate; never use it against a real server.

## Known limits

- **No `EnableRetryOnFailure`.** Transient-fault retries matter for Azure SQL, but they conflict
  with explicit transactions. Add them when deploying.
- **Advisory:** `System.Security.Cryptography.Pkcs` 9.0.4 (high, GHSA-846f-f764-76mx) now comes in
  through the SQL Server client. It was already flagged in earlier pieces at 9.0.0. Upgrading
  transitive packages needs your approval.
- **The integration tests need Docker** locally, and take about 2½ minutes instead of 17 s with
  in-memory SQLite. That's the cost of a real engine; the unit tests (0.3 s) are unaffected.
