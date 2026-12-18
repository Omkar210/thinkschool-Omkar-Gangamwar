# Day 11 / piece 43: profile a slow endpoint

## Assignment

Add a deliberately slow endpoint to the Week-1 API (an N+1 plus a missing index). Profile it: p50 and
p99 under load, the SQL it emits, and the execution plan. Paste the baseline p50/p99, the offending
SQL and the plan, and state the two biggest problems found.

## Status

| Phase | What | State |
|---|---|---|
| 1 | Copy of the Quotes API with the slow endpoint, seed script, endpoint verified | done |
| 2 | Baseline load test (k6): p50, p95, p99 | done |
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

## Phase 2: baseline under load (k6 2.4.0)

Script: `perf/load-test.js`. Raw k6 output and JSON summaries: `perf/results/`.
Machine: AMD Ryzen 7 4800HS, 16 logical processors, 7.4 GB RAM, Windows 11. API (Release build),
k6 and the SQL Server 2022 container all run on this one machine, 2026-12-18.

Setup, identical for every run: `GET /api/perf/authors-with-quotes?take=50` (51 SQL queries per
request), 15 s warm-up that is not recorded, then fixed virtual users (VUs) each sending the next
request as soon as the last one finishes. EF Core command logging is off during these runs.

### Baseline result (the numbers to beat)

| Run | VUs | Length | Requests | Req/s | p50 | p95 | p99 | max | Failed |
|---|---|---|---|---|---|---|---|---|---|
| Reference, no queueing | 1 | 30 s | 37 | 1.23 | 773 ms | 1.02 s | 1.08 s | 1.09 s | 0 |
| Run 1 | 10 | 60 s | 105 | 1.65 | 6.00 s | 6.71 s | 7.02 s | 7.29 s | 0 |
| Run 2 | 10 | 60 s | 100 | 1.59 | 6.30 s | 7.73 s | 7.96 s | 8.18 s | 0 |
| Run 3 | 10 | 60 s | 110 | 1.79 | 5.35 s | 6.98 s | 7.14 s | 7.16 s | 0 |

**Baseline at 10 users: p50 5.35 to 6.30 s (middle run 6.00 s), p99 7.02 to 7.96 s (middle run 7.14 s),
about 1.6 to 1.8 requests per second.** All checks passed in every run (HTTP 200 and a non-empty
author list).

How to read it:

- With 1 user a request takes about 0.77 s and the server does 1.23 requests per second. With 10 users
  it does only 1.4 times as many (1.6 to 1.8), not 10 times, so the server is saturated: the extra
  users just wait in line. That is why p50 jumps from 0.77 s to about 6 s. Rough check:
  10 users / 1.68 req/s = 5.95 s per request, which matches the measured p50.
- Run-to-run spread is large (p50 5.35 to 6.30 s). Only differences bigger than that spread mean
  anything when the fix is measured in phase 4.
- p99 is computed from only 100 to 110 requests per run, so it is close to the maximum. Treat it as
  "the slow end", not a precise number.

### Bug found in my own measurement (first attempt discarded)

My first baseline run tried to switch EF Core command logging off with an environment variable whose
name contains dots (`Serilog__...Microsoft.EntityFrameworkCore.Database.Command`). Bash refused to
export it (`export: not a valid identifier`) and the script carried on, so the API logged
**17,959 SQL command lines** during the load. I found it by counting `Executed DbCommand` lines in
the API log after the run, and discarded those results. The fix passes the setting as a command-line
argument (`-- "--Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command=Warning"`),
and the rerun logged 0 command lines. The discarded runs measured p50 5.44, 5.72 and 5.75 s and
p99 6.19, 7.34 and 6.99 s, which is inside the spread of the clean runs, so logging was not what
dominated the time. The clean results above are the baseline.

### Phase 2 test and result log

| Check | Command or action | Actual result |
|---|---|---|
| k6 installed | `winget install GrafanaLabs.k6` | v2.4.0 (first two attempts hung on the Windows admin prompt, then error 1618 because the first installer still held the lock; the third attempt succeeded) |
| API healthy before load | `GET /health` | 200 |
| Responses are correct under load | k6 `check` on every request | 100% passed in all 4 recorded runs, 0 failed requests |
| Command logging really off | count `Executed DbCommand` in API log | 0 (first attempt: 17,959) |

Not run in phase 2: the existing unit and integration suites.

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

Phase 2 load test (same settings as above, plus these two changes so the numbers are comparable and
clean: start the API with command logging off and on port 5290):

```powershell
$env:ASPNETCORE_URLS = "http://localhost:5290"
dotnet run -c Release --no-launch-profile -- "--Serilog:MinimumLevel:Override:Microsoft.EntityFrameworkCore.Database.Command=Warning"
# second terminal, in "Day-11/piece 43/perf":
k6 run -q -e VUS=10 -e DURATION=15s load-test.js          # warm-up, not recorded
k6 run --summary-trend-stats="avg,med,p(90),p(95),p(99),max" --summary-export=results/run.json -e VUS=10 -e DURATION=60s load-test.js
```

The password is for this disposable local container only. Cleanup: `docker rm -f perf-lab`, then clear
the `$env:` variables above.

## Known limitations

- Load client, API and SQL Server share one Windows machine, so numbers show relative change here,
  not production capacity.
- The response is 1.6 MB, so JSON serialization and the network copy are part of every measurement.
