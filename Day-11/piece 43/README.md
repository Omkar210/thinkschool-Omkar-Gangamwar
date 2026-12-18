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
| 3 | The SQL it emits and the execution plan | done |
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

## Phase 3: the SQL and the execution plan

Evidence files in `perf/results/`: `sql-one-request.txt` (all 51 commands of one request),
`plan-query1-actual.sqlplan` and `plan-query2-actual.sqlplan` (open in SSMS or Azure Data Studio to see
the plan drawing), `plan-output.txt` (raw sqlcmd output with the IO and time numbers).
Script that produced the plan numbers: `perf/capture-plan.sql`.

### The offending SQL (one request, `take=50`, from the API log)

EF Core sent **51 commands** for this one HTTP request (`Executed DbCommand` count, one TraceId).

Command 1, once per request (the author list):

```sql
SELECT TOP(@p) [q0].[Author]
FROM (
    SELECT DISTINCT [q].[Author]
    FROM [Quotes] AS [q]
    WHERE [q].[IsDeleted] = CAST(0 AS bit)
) AS [q0]
ORDER BY [q0].[Author]
```

Commands 2 to 51, the same text 50 times, only `@author` changes (this is the N+1):

```sql
SELECT [q].[Id], [q].[Author], [q].[IsDeleted], [q].[OwnerId], [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[IsDeleted] = CAST(0 AS bit) AND [q].[Author] = @author
```

Time inside the database for that request, from EF's own timings: command 1 took 24 ms, commands 2 to 51
took 717 ms in total (12 to 25 ms each, average 14.3 ms). That is 741 ms of the 924 ms request, about 80%.
The `WHERE [q].[IsDeleted] = 0` part is not in the C#: it is the global query filter for soft delete.

### The execution plan (actual plan, SQL Server 2022, `STATISTICS XML ON`)

Per-author query (commands 2 to 51), for `@author = 'Author 0001'`:

| What | Value |
|---|---|
| Plan shape | `Clustered Index Scan` on `PK_Quotes`, then `Parallelism (Gather Streams)` |
| Rows read by the scan | **100,000** (the whole table) |
| Rows it returned | **100** (0.1%) |
| Logical reads | **8,787 pages** (about 69 MB read from memory), scan count 17 |
| CPU time / elapsed time | 48 ms / 20 ms (the work is spread over parallel threads) |
| Degree of parallelism | 16 for a query that returns 100 rows |
| Seek on `Author` | none, there is no index to seek on |
| SQL Server's own hint | missing index, **estimated improvement 99.27%** |

The missing-index hint inside the plan, in SQL Server's words: key on `[Author]`, `[IsDeleted]` (equality),
include `[Text]`, `[OwnerId]`. The author-list query (command 1) also scans all 100,000 rows (8,787 logical
reads, 163 ms CPU, 35 to 40 ms elapsed) and then hash-aggregates and sorts them; its own hint is
88.9% for an index on `[IsDeleted]` including `[Author]`.

Arithmetic for the whole request: 51 statements, each reading the same 8,787 pages, is
about 448,000 logical reads (about 3.5 GB of pages read from memory) to return 5,000 quotes. CPU time
per request is about 163 ms + 50 x 48 ms = 2.6 s, spread over parallel threads. That fits the load test:
at 10 users the server could only finish about 1.7 requests a second, which points to SQL Server CPU, not
the network (everything is on localhost). I did not measure CPU use during the load runs, so this is an
inference, not a measured result.

### What this says about the two biggest problems (hypothesis stated in phase 1, now backed by evidence)

1. **Missing index on `Quotes.Author`.** Every per-author query reads 100,000 rows and keeps 100.
   Evidence: `Clustered Index Scan`, 8,787 logical reads for 100 rows, and SQL Server's own 99.27% hint.
2. **N+1 queries.** The same statement is sent 50 times where one grouped query would do.
   Evidence: 51 `Executed DbCommand` entries for one request.

Honest caveat: on localhost the round trip itself is cheap, and problem 1 multiplies problem 2 (50 scans
instead of 1). I cannot yet say how much each one costs on its own. Phase 4 measures all four combinations
(baseline, index only, one query only, both) so the ranking comes from data, not from this reasoning.
A third, smaller waste is also visible: whole `Quote` entities are loaded (5 columns, including the wide
`Text`), and they are change-tracked, although the response uses 3 columns and nothing is saved.

### Phase 3 test and result log

| Check | Command or action | Actual result |
|---|---|---|
| One request = 51 commands | count `Executed DbCommand` for one TraceId in the API log | 51 (1 + 50) |
| All 50 per-author statements are identical | count distinct SQL text | one text, 50 times |
| Plan is the ACTUAL plan, not an estimate | `SET STATISTICS XML ON` and run via `sp_executesql` | yes, plan has `RunTimeCountersPerThread` |
| Scan reads the whole table | plan `ActualRowsRead` summed over threads | 100,000 read, 100 returned |
| IO per query | `SET STATISTICS IO ON` | 8,787 logical reads, scan count 17, 0 physical reads (table is cached, so no disk cost is hidden here) |
| Missing-index hint | plan `MissingIndexes` element | present: 99.27% (query 2), 88.95% (query 1) |

Not run in phase 3: the existing unit and integration suites; no code changed in this phase.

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
