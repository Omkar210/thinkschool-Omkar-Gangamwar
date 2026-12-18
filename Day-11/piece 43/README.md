# Day 11 / piece 43: profile a slow endpoint

## Assignment

Add a deliberately slow endpoint to the Week-1 API (an N+1 plus a missing index). Profile it: p50 and
p99 under load, the SQL it emits, and the execution plan. Paste the baseline p50/p99, the offending
SQL and the plan, and state the two biggest problems found.

## Status

| Phase | What | State |
|---|---|---|
| 1 | Copy of the Quotes API with the slow endpoint, seed script, endpoint verified | done |
| 2 | Baseline load test (k6): p50, p95, p99 | not started |
| 3 | The SQL it emits and the execution plan | not started |
| 4 | Fix, re-measure four setups, characterization test, final answer | not started |

## What this piece is

`Day-11/piece 43/` is a copy of `Day-05/piece 33` (the latest Week-1 Quotes API, same pattern as the
earlier pieces) plus three additions:

- `QuotesApi/Extensions/PerfEndpointRouteBuilderExtensions.cs`: `GET /api/perf/authors-with-quotes?take=50`.
- `QuotesApi/Contracts/PerfContracts.cs`: the response type.
- `perf/seed-quotes.sql`: 100,000 quotes by 1,000 authors (100 each, interleaved through the table).

The endpoint is only mapped when `Perf:EnableSlowEndpoint` is `true` (default `false` in
`appsettings.json`), so it never exists in a normal deployment.

### Why it is slow (the plan, to be proven with measurements in phases 2 to 4)

1. **N+1.** One query lists `take` authors, then one more query per author loads that author's
   quotes: `1 + 50 = 51` round trips per request.
2. **Missing index.** `Quotes` has no index on `Author`
   (see `Migrations/20261209130012_InitialSqlServer.cs`), so each per-author query scans the whole table.

Also wasteful: whole tracked `Quote` entities are loaded, not just the three columns the response uses.
This is a hypothesis until phases 3 and 4 measure it. Nothing here is claimed as a result yet.

## Phase 1 test and result log

Checks run on this machine, 2026-12-18, Release build, throwaway SQL Server 2022 container.

| Check | Command or action | Actual result |
|---|---|---|
| Solution builds | `dotnet build QuotesApi.slnx -c Release` | Build succeeded, 0 errors, 18 warnings (the known NU1902/NU1903 package advisories, same as piece 33) |
| API starts and migrates | `dotnet run -c Release --no-build` with the settings below | started, `GET /health` returned 200 |
| Seed script | `sqlcmd -i seed-quotes.sql` | 100000 quotes, 1000 authors |
| Slow endpoint works | `GET /api/perf/authors-with-quotes?take=50` | 200, 50 authors in the response, 1,680,591 bytes |
| Endpoint is slow | same request, 3 timed calls with `curl` (not a load test) | 1.60 s, 1.09 s, 0.96 s |
| N+1 visible | count `Executed DbCommand` lines in the API log per request | 51 per request (1 + 50) |
| Bad input rejected | `?take=0` | 400 with a `take` validation error |

Not run in phase 1: the existing unit and integration test suites (nothing existing was changed except
a flagged `if` in `Program.cs` and a default `false` setting).

## How to run (phase 1)

```powershell
docker run -d --name perf-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14342:1433 mcr.microsoft.com/mssql/server:2022-latest
cd "Day-11/piece 43/QuotesApi"
$env:ConnectionStrings__Quotes = "Server=localhost,14342;Database=Quotes;User Id=sa;Password=Lab!Passw0rd#7;TrustServerCertificate=True;Encrypt=True"
$env:Jwt__SigningKey = [Convert]::ToBase64String((1..32 | ForEach-Object { Get-Random -Maximum 256 }) -as [byte[]])
$env:Entra__TenantId = "11111111-2222-3333-4444-555555555555"   # placeholders: no Entra token is used
$env:Entra__ClientId = "66666666-7777-8888-9999-000000000000"
$env:Entra__AppIdUri = "api://perf-lab"
$env:Perf__EnableSlowEndpoint = "true"
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run -c Release          # starts, creates the tables, listens on http://localhost:5282
```

In a second terminal, once the API has started once (it creates the tables):

```powershell
docker cp "Day-11/piece 43/perf/seed-quotes.sql" perf-lab:/tmp/seed.sql
docker exec perf-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -d Quotes -i /tmp/seed.sql
curl "http://localhost:5282/api/perf/authors-with-quotes?take=50"
```

The password is for this disposable local container only. Cleanup: `docker rm -f perf-lab`, then clear
the `$env:` variables above.

## Known limitations

- Load client, API and SQL Server share one Windows machine, so numbers show relative change here,
  not production capacity.
- The response is 1.6 MB, so JSON serialization and the network copy are part of every measurement.
