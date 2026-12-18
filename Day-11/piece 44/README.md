# Day 11, piece 44: drop p99 by 10 times

Assignment: eliminate the N+1, add the right index, re-measure under the same load, and document the before and
after plans. Paste before and after p99 (target: at least 10 times better), the changes, and the plans.

This piece continues [piece 43](../piece%2043/README.md) (profile the slow endpoint). It starts as a copy of piece 43
after its merge (the endpoint, the `?mode=nplus1|single` switch, the `(Author, IsDeleted)` index migration and the
k6 script). Piece 43 got p50 9.2 times better but p99 only 2.8 times better, so the target is not met yet.

## Status

| Phase | What | State |
|---|---|---|
| 1 | Copy piece 43, rebuild the 100,000-row database, re-measure the baseline (5 runs, pooled p99, CPU sample) | done |
| 2 | Covering index migration, plans before and after, regression test | done |
| 3 | Measure the fixed setup against the baseline | done |
| 4 | If the p99 is still short of 10 times: find the next bottleneck with evidence and try one more fix | done (diagnosis only, no further code fix justified) |
| 5 | Final README, full test run | done |

## The exercise answer in one place

**p99 before and after** (k6, 10 users, 60 s, 5 runs each, same machine, same script, 5,000 quotes checked in every response):

| | Before (N+1, no index) | After (one query, covering index) | Improvement |
|---|---|---|---|
| p99, all requests of 5 runs pooled | **10.6 s** (529 requests) | **1.00 s** (4,645 requests) | **10.6 times** |
| p99, middle run of 5 | 6.62 s | 944 ms | 7.0 times |
| p50 | 5.92 s | 588 ms | 10.1 times |
| Requests per second | 1.6 | 15.5 | 9.7 times |

**Target (at least 10 times): met on the pooled number, with a thin margin; not met against the typical baseline run
(7.0 times).** The baseline's pooled p99 is raised by one bad run (run 4, 11.07 s; the other four were 6.5 to 7.1 s).
I show both numbers rather than choose the one that looks best. See phase 3.

**Changes made:**

1. **N+1 removed:** `?mode=single` reads the first 50 authors (1 query), then all their quotes in one query
   (`WHERE Author IN (...)`), projected straight into the response type (3 columns, no tracked entities) and grouped in
   memory. 51 SQL commands became 2. (`Include` and split queries do not apply: `Author` is a text column on `Quotes`,
   not a navigation property to an authors table.)
2. **Index:** `IX_Quotes_Author_IsDeleted` on `Quotes (Author, IsDeleted) INCLUDE (Text)`, through two reviewed EF
   migrations (piece 43 created the two-column version; `CoverQuotesAuthorIndexWithText` adds `INCLUDE (Text)`).
3. **Tests:** the answer is pinned by tests that compare both modes (same data, same JSON), plus a test that the index
   exists with the right columns.

**Before and after plans** (full detail and the three index states in phase 2; plan files in `perf/results/`):

| Statement | Before | After |
|---|---|---|
| One author's quotes, sent 50 times (N+1) | Clustered Index Scan, parallel, 8,787 reads each, 440,000 reads for the 50 | gone: replaced by the next row |
| All 50 authors' quotes (one query) | not in the baseline | Index Seek, 50 seeks, **601 reads**, 51 ms CPU (with the narrow index it still scanned: 8,787 reads, 341 ms CPU) |
| Author list | Clustered Index Scan, Hash Match, Sort, 8,787 reads | Index Scan + Stream Aggregate, 409 reads |
| Whole request | **448,137 reads** | **1,010 reads** (440 times fewer) |

Before plan: `perf/results/plan-none-nplus1-q2.sqlplan`. After plan: `perf/results/plan-covering-single-q2.sqlplan`.

## Method (same for every setup)

- Machine: AMD Ryzen 7 4800HS (16 logical processors), 7.4 GB RAM. API (Release build), k6 and SQL Server 2022
  (Docker) all run on it, so numbers show relative change only.
- Data: 100,000 quotes, 1,000 authors, from `perf/seed-quotes.sql`.
- Load: `GET /api/perf/authors-with-quotes?take=50`, 10 virtual users (closed model), 60 s, k6 2.4.0, script
  `perf/load-test.js`. Each response is checked to contain exactly 5,000 quotes.
- Before each setup: 15 s warm-up (not recorded), then 1 user for 30 s, then **5** runs of 10 users for 60 s.
- SQL command logging is off during load (a bug in my first piece 43 attempt left it on; it is checked here too:
  `Microsoft.EntityFrameworkCore.Database.Command=Warning`).
- **Pooled p99:** one run has only about 100 requests, so its p99 is nearly its single slowest request. For the
  headline number all requests of the 5 runs are pooled and the percentile is computed on them
  (`perf/pool_p99.py`, linear interpolation like k6). The per-run values are shown too.
- CPU sample: one extra 60 s run, cumulative CPU time of the API process, k6 and the SQL Server container read 45 s
  apart (Windows process counters and the container's cgroup `cpu.stat`). 16.0 cores is the maximum.

## Phase 1: the baseline, measured again

Setup: N+1 mode (`mode=nplus1`), index `IX_Quotes_Author_IsDeleted` dropped (`perf/index-off.sql`), so this is the
original slow endpoint. Raw files: `perf/results/base-nplus1-noindex-*`.

| | requests | p50 | p99 |
|---|---|---|---|
| 1 user, 30 s | 38 | 772 ms | 968 ms |
| Run 1 (10 users, 60 s) | 110 | 5.85 s | 6.47 s |
| Run 2 | 100 | 6.04 s | 7.11 s |
| Run 3 | 110 | 5.91 s | 6.62 s |
| Run 4 | 99 | 5.92 s | 11.07 s |
| Run 5 | 110 | 5.88 s | 6.54 s |
| **Pooled, 5 runs** | **529** | **5.92 s** | **10.6 s** |

0 failed requests and 0 failed checks in all runs. About 1.6 requests per second.

How to read the p99: run 4 had a few requests of 8 to 11 s while the other 4 runs stayed under 7.2 s. The pooled p99
(10.6 s) is therefore pulled up by that one run; the typical run is about 6.6 s. Both are shown on purpose:

- **Strict reading:** the 10 times target is measured against the pooled 10.6 s, so the fixed setup needs a pooled
  p99 of about 1.06 s or less.
- **Harsher reading:** against the typical run (6.6 s) the target would be about 0.66 s. I will report both
  multiples for the final setup and aim for the harsher one.

### Where the time goes (CPU sample during the baseline, 10 users)

| Process | CPU used | Of 16 cores |
|---|---|---|
| SQL Server (container) | **8.83 cores** | 55% |
| API process | 0.49 cores | 3% |
| k6 | 0.08 cores | under 1% |

The baseline is bound by SQL Server's CPU: every request makes it scan the 100,000-row table 51 times. The API and the
load generator are almost idle. This answers a question left open in piece 43 (it could only guess): at the baseline,
k6 and the API are **not** the limit. Whether that is still true after the fix is measured in later phases.

## Phase 2: the covering index

### What changed

| File | Change |
|---|---|
| `QuotesApi/Data/QuotesDbContext.cs` | `quote.HasIndex(q => new { q.Author, q.IsDeleted }).IncludeProperties(q => q.Text)` |
| `QuotesApi/Migrations/20261218094410_CoverQuotesAuthorIndexWithText.cs` (+ Designer, snapshot) | generated by `dotnet ef migrations add`, reviewed: `Up` drops `IX_Quotes_Author_IsDeleted` and creates it again with `INCLUDE (Text)`; `Down` goes back to the two key columns. Nothing else. |
| `QuotesApi.Tests.Integration/PerfEndpointTests.cs` | one new test: after the migrations, the index has keys `Author`, `IsDeleted` and includes `Text` |

Why `INCLUDE (Text)`: in piece 43 SQL Server ignored the two-column index for the one-query statement, because for
5,000 rows it would need 5,000 key lookups (a trip to the table for each row to read `Text`), which costs more than one
scan. A covering index holds every column the statement reads, so no lookup is needed. The `mode=single` statement reads
`Id` (always in a non-clustered index, as the clustered key), `Author`, `Text` and filters on `IsDeleted`: all four
are in this index. The price is size: the index is **61 MB (7,873 pages)** next to a 65 MB table (8,366 pages), and every
insert or update of `Text` now also writes the index.

### The same three statements in three index states

Statements as EF Core sends them (copied from the API log; `perf/capture-plan.sql` and `perf/capture-plan-fixed.sql`,
run with `SET STATISTICS IO, TIME, XML ON` so each one gives logical reads and the actual plan).
Logical read = one 8 KB page read from memory. CPU and elapsed time are from one execution each, so use them as a rough
guide; the logical reads are exact and repeatable.

| Statement | No index | Narrow index (keys only, piece 43) | Covering index (this piece) |
|---|---|---|---|
| **Q1** author list (`DISTINCT Author ... TOP 50`) | 8,787 reads, Clustered Index Scan, Hash Match, Sort, parallel | **36** reads, Index Scan + Stream Aggregate | 409 reads, Index Scan + Stream Aggregate |
| **Q2** one author's quotes (N+1 mode, sent 50 times) | 8,787 reads, Clustered Index Scan, parallel, 63 ms CPU | 319 reads, Index Seek + Key Lookup | 325 reads, Index Seek + Key Lookup |
| **Q3** all quotes of 50 authors (`mode=single`) | 8,787 reads, Clustered Index Scan + Filter, parallel, 374 ms CPU | 8,787 reads, same scan (index ignored), 341 ms CPU | **601** reads, Index Seek per author (50 seeks), 51 ms CPU, 67 ms elapsed |

What this shows:

- **Q3 is where the covering index pays**: 8,787 to 601 reads (14.6 times fewer), CPU 341 ms to 51 ms.
- **Q2 is not covered**, because the N+1 statement also reads `IsDeleted` and `OwnerId` for the whole entity, so it still
  does key lookups (319 vs 325 reads, no difference). This is one more reason to leave the N+1 mode: it cannot use the
  covering index.
- **Q1 got worse in reads**: 36 to 409 pages, because the index is now wider and scanning it reads more pages. It is
  still only about 4 to 8 ms of CPU, so this is a cost I accept, not a gain. A narrow index would serve Q1 best, but
  one index that serves both Q1 and Q3 is simpler than two.
- Reads for one whole request, added up from the rows above (computed, not measured end to end):

| Request | Statements | Logical reads |
|---|---|---|
| Baseline: N+1, no index | Q1 + 50 x Q2 | 8,787 + 50 x 8,787 = **448,137** |
| N+1 with the narrow index (setup B in piece 43) | Q1 + 50 x Q2 | 36 + 50 x 319 = 15,986 |
| One query, narrow index (setup D in piece 43) | Q1 + Q3 | 36 + 8,787 = 8,823 |
| **One query, covering index (target setup)** | Q1 + Q3 | **409 + 601 = 1,010** |

That is about 440 times fewer page reads than the baseline. Reads are only one part of the time (see phase 3 for the
measured latency), but they are what the 8.8 busy cores at the baseline were spent on.

Plan files (open in SSMS or Azure Data Studio): `perf/results/plan-none-nplus1-q2.sqlplan` (before),
`plan-covering-single-q2.sqlplan` (after), plus the Q1 plans and the narrow-index Q3 plan. Full IO and time output:
`plan-<state>-<nplus1|single>-statements.txt`.

### Tests

| Check | Command | Actual result |
|---|---|---|
| Migration reviewed before it ran | read the generated `.cs` | only drop and create of the same index, with `Include` |
| Migration applied to the perf database | API start, then `sys.index_columns` | keys `Author`, `IsDeleted`; included `Text`; `__EFMigrationsHistory` latest = `20261218094410_CoverQuotesAuthorIndexWithText` |
| New test + the 9 perf tests + the database tests | `dotnet test QuotesApi.Tests.Integration --filter "FullyQualifiedName~PerfEndpointTests\|FullyQualifiedName~DatabaseTests"` | **16 passed**, 0 failed |

Not shown: the new index test failing on the old code. It checks the database after migrations, so proving it would
mean deleting the new migration and rebuilding. I did not do that; its value is guarding against a future change, and
the query on `sys.index_columns` above shows the real state.

## Phase 3: the fixed setup under the same load

Setup: `mode=single` (2 SQL commands) with the covering index in place. Same method as the baseline: warm-up, 1 user for
30 s, 5 runs of 10 users for 60 s, 5,000 quotes checked in every response. Raw files: `perf/results/fixed-single-covering-*`.

| | requests | p50 | p99 |
|---|---|---|---|
| 1 user, 30 s | 403 | 57 ms | 118 ms |
| Run 1 (10 users, 60 s) | 896 | 601 ms | 1.05 s |
| Run 2 | 917 | 594 ms | 1.10 s |
| Run 3 | 955 | 578 ms | 874 ms |
| Run 4 | 942 | 588 ms | 876 ms |
| Run 5 | 935 | 588 ms | 944 ms |
| **Pooled, 5 runs** | **4,645** | **588 ms** | **1.00 s** |

0 failed requests and 0 failed checks. About 15.5 requests per second (baseline: 1.6).

### Before and after (10 users, 60 s, 5 runs each)

| | Baseline (N+1, no index) | Fixed (one query, covering index) | Improvement |
|---|---|---|---|
| Requests measured | 529 | 4,645 | |
| p50 | 5.92 s | 588 ms | **10.1 times** |
| p95 | 6.94 s | 831 ms | 8.3 times |
| **p99, pooled** | **10.6 s** | **1.00 s** | **10.6 times** |
| p99, middle run of 5 | 6.62 s | 944 ms | 7.0 times |
| Throughput | 1.6 requests/s | 15.5 requests/s | 9.7 times |
| SQL commands per request | 51 | 2 | 25 times fewer |
| Logical reads per request (computed in phase 2) | 448,137 | 1,010 | 440 times fewer |
| 1 user, p50 / p99 | 772 ms / 968 ms | 57 ms / 118 ms | 13.5 times / 8.2 times |

### Is the target met?

- **Yes on the pooled reading, with a thin margin:** pooled p99 went from 10.6 s to 1.00 s, 10.6 times. Pooled p50 is
  10.1 times better.
- **No on the harsher reading:** the baseline's pooled p99 (10.6 s) is pulled up by a single run (run 4: 11.07 s, while
  the other four were 6.5 to 7.1 s). Against the typical baseline run (6.62 s), the fixed setup's typical run (944 ms) is
  only **7.0 times** better.
- So the honest statement is: p99 improved between 7 and 10.6 times depending on how the baseline's one bad run is
  treated, and the 10 times target is met only on the pooled number. I would not call the margin safe: one more slow run
  in the baseline would change the multiple without anything changing in the code.

### CPU sample during the fixed setup (10 users)

| Process | Baseline | Fixed | Of 16 cores |
|---|---|---|---|
| SQL Server (container) | 8.83 cores | **1.42 cores** | 9% |
| API process | 0.49 cores | **2.25 cores** | 14% |
| k6 | 0.08 cores | **1.01 cores** | 6% |
| Total | 9.4 | 4.7 | 29% |

The database is no longer the busy part: it went from 8.8 cores to 1.4. The work moved to the API (building and writing
1.68 MB of JSON per request) and k6 (reading and parsing that JSON for the checks). Together the three use only 4.7 of
16 cores, yet 10 users get only 15.5 requests per second against 13.4 for **one** user. So something that is not total
CPU now limits throughput: about 64 ms of a serial step per request (1 / 15.5). I have not found out what it is. It could be
the single-threaded JSON writing and parsing of a 1.68 MB body, the Docker network path, or k6 itself. This is the open
question for phase 4; I am not guessing an answer here.

## Phase 4: what limits the fixed setup now

Question left by phase 3: 10 users get 15.5 requests per second, one user gets 13.4, and the machine is at 29% CPU, so
something other than CPU is limiting. All experiments below use the fixed setup (`mode=single`, covering index), the
same machine, 10 users. Each one changes one thing. The scripts are in `perf/diagnosis/`. The numbers come from one or
two 30 to 60 s runs each, so treat them as evidence of direction, not as precise measurements.

| # | Experiment | Result | What it rules out |
|---|---|---|---|
| E1 | Same load, but k6 does not parse the response body (`perf/diagnosis/load-noparse.js`) | p50 578 to 589 ms, 16.1 to 16.5 requests/s (phase 3: 588 ms, 15.5) | **k6's JSON parsing is not the limit** |
| E2 | API started with server garbage collection (`DOTNET_gcServer=1`) | p50 568 to 595 ms, 16.2 to 16.9 requests/s | **Garbage collection mode is not the limit** |
| E3 | The one-query statement run inside the container, 10 parallel sessions, no API (`sqlcap.sql`, result kept in the server) | 146 statements/s (1 session: 27/s) | **SQL Server executing the query is not the limit** (about 10 times the 15.5/s) |
| E4 | `take` = 10, 25, 50, 100 (response 0.34, 0.84, 1.68, 3.36 MB) | 76.2, 33.3, 15.7, 8.5 requests/s, p50 127, 292, 592, 1,130 ms | Throughput times response size is **constant at 26 to 29 MB/s**: the limit scales with the bytes moved, not with the number of requests |
| E5 | **Temporary** timers in the endpoint (removed again, not committed) | whole request 617 ms: author list 24 ms, **quotes query plus reading the rows 566 ms**, JSON writing and the rest 27 ms; the API's own request log says 586 ms against 592 ms seen by k6 | The time is **inside the API, waiting for the 5,000 rows**. Not JSON writing, not the network to k6 |
| E6 | Connection string `Packet Size=32767` (bigger network packets to SQL Server) | q2 median 564 ms (no change) | **TDS packet size is not the limit** |
| E7 | Pull the same 5,000 rows from the Windows host through the Docker port, with PowerShell clients and no API | 1 client 21.6 queries/s, 10 clients 32.5 queries/s | Even without the API, fetching these rows through the Docker port tops out at about twice the API's rate |
| E8 | Pull the same 5,000 rows with `sqlcmd` **inside** the container (no Docker port), writing to `/dev/null` | 1 session 74 queries/s, 10 sessions **322 queries/s** | The same data moves about 10 times faster without the Docker port |

### What I conclude, and how sure I am

- **Observed:** the remaining time (92% of a request, 566 of 617 ms) is spent getting the 5,000 rows from SQL Server
  into the API. It is not the query (E3, E8), not k6 (E1), not garbage collection (E2), not packet size (E6), not JSON
  writing (E5). It scales with bytes moved (E4).
- **Likely, not proven:** the path from the Windows host into the SQL Server container (Docker Desktop's port forwarding)
  is the narrow part. Support: E8 moves the same rows 10 times faster without it, and E7 shows a ceiling through it
  even without the API. Against "proven": E7's PowerShell clients are slow readers themselves, E8 uses `sqlcmd` instead
  of the .NET driver, and I did not run the API inside Docker next to the database, which would be the direct test
  (it needs a .NET runtime image that is not on this machine, so I did not download one without asking).
- **What this means for the target:** the 10 times p99 improvement was reached with database changes only (1 query instead
  of 51, plus the covering index). The next gain would come from the environment, not from the code. In a real
  deployment the API and database talk over a normal network, and these numbers will differ in both directions.

### Why no further code fix

I looked for a change to make and found none that the evidence supports:

- Fewer bytes from SQL Server would help (E4), but every byte is data the endpoint must return (`Text` is most of
  the 1.4 MB). Dropping columns or rows would change the answer, and the 5,000-quote check in k6 would fail.
- Caching the result would hide the cost for a repeated request instead of removing it, which I ruled out in the design.
- Garbage collection settings and the packet size were tested and did nothing.

Adding code without evidence that it helps is what the project rules say not to do. The temporary timers from E5 are
removed (`git diff` against phase 3 shows no change to `QuotesApi/`).

## Phase 5: tests and results log

| Check | Command | Actual result |
|---|---|---|
| Whole solution, Release | `dotnet test QuotesApi.slnx -c Release` | **243 unit passed, 139 integration passed, 0 failed, 0 skipped**, exit 0 (piece 43 had 138 integration tests; the extra one is the index test) |
| Baseline, 5 runs | k6 via `perf/` scripts | 529 requests, 0 failed requests, 0 failed checks |
| Fixed setup, 5 runs | same | 4,645 requests, 0 failed requests, 0 failed checks |
| Fix returns the same data | `SingleMode_ReturnsExactlyTheSameAnswerAsNPlusOneMode`, 5,000-quote check in k6 | passed |
| Not run | other databases, other data sizes, a database on a real network, API and database in one Docker network | |

## Concepts, in plain words

- **p99 and pooling:** p99 is the time 99% of requests beat. A 60 s run of a slow endpoint has about 100 requests, so its p99
  is nearly its single worst request. Pooling several runs gives more requests per percentile, at the price of letting one
  bad run set the number, as run 4 did here.
- **N+1:** one query for a list, then one more per item. Fix: one query for all items, grouped in memory. For related
  tables EF Core also offers `Include` (one JOIN) and `AsSplitQuery` (one query per table, still a constant count).
- **Projection:** `Select(q => new QuoteResponse(...))` makes SQL fetch only the 3 columns needed and skips change tracking.
- **Covering index:** an index that holds every column the query reads (`INCLUDE`), so SQL Server never goes back to the
  table. Costs disk (61 MB here) and write time.
- **Key lookup:** going back to the table for a column the index lacks. For thousands of rows the optimizer prefers a scan.
- **Logical reads:** 8 KB pages read from memory; repeatable, unlike milliseconds.
- **Bottleneck moves:** after the database cost fell, the limit moved to moving the rows into the API.

Python comparison: the same fixes in Django are `prefetch_related` / `select_related` and `.only("id", "author", "text")`;
in SQLAlchemy `selectinload` / `load_only`; in Postgres you would read the plan with `EXPLAIN (ANALYZE, BUFFERS)` and add
`CREATE INDEX ... INCLUDE (text)`.

## What if I change X

| Change | Expected effect | Basis |
|---|---|---|
| `take=500` | N+1 about 10 times worse; single query still 2 commands but 10 times the bytes (about 17 MB per response) | measured: response time scales with bytes (phase 4, E4) |
| Drop `INCLUDE (Text)` | the one-query statement scans the table again (8,787 reads instead of 601) | measured in phase 2 |
| Database on another machine | N+1 gets much worse (51 round trips instead of 2) | predicted, not measured |
| Remove `IsDeleted` from the index | the query filter `IsDeleted = 0` can no longer use the second key column | predicted |
| Add caching | repeated requests get fast; the first one is unchanged and the cost is hidden, not removed | predicted |

## Playbook: p99 is bad and you must cut it

1. Pool enough requests (several runs) and look at p50 and p99 together, and at the per-run p99 to see outliers.
2. Count SQL commands per request. Many identical statements: N+1.
3. Get the actual plan for the worst statement. Scan returning few rows: index. Many key lookups: covering index or a different query shape.
4. Change one thing, re-measure the same way, keep every run.
5. When the database cost falls, sample CPU per process and change one variable at a time to find the next limit before touching code.
6. State the multiple against more than one baseline view if one run dominates.

## Mentor review questions, with short answers

1. **Why did p50 improve 10 times but typical-run p99 only 7 times?** The slow tail of the fast setup is dominated by fixed costs (moving 1.68 MB), which do not shrink with the database work.
2. **Why `INCLUDE (Text)` and not just `(Author, IsDeleted)`?** With only the keys, the optimizer chose a full scan for 5,000 rows because 5,000 key lookups cost more; covering removed the lookups (8,787 to 601 reads).
3. **Why not `Include` or `AsSplitQuery`?** There is no related table; `Author` is a column. Single query plus in-memory grouping is the equivalent.
4. **How do you know the remaining time is not your code?** Timers inside the endpoint (removed again) and eight experiments: GC mode, k6 parsing, packet size changed nothing; the same rows move 10 times faster without the Docker port.
5. **What would make the 10 times claim wrong?** Another baseline run slower or faster changes the pooled p99; only 5 runs of 60 s were taken on one machine, with the load generator and database sharing it.

## Quiz (answers can wait)

1. Why is the pooled p99 of the baseline higher than the p99 of four of its five runs?
2. Why does the covering index not help the N+1 statement?
3. At 10 users, 15.5 requests per second and 1.68 MB each: what throughput in MB/s is that, and why does it matter?
4. What would you measure next to prove the Docker port is the narrow part?
5. Why did the author-list statement get more logical reads (36 to 409) and why did I accept it?

## Limits

One Windows machine; the API, k6 and SQL Server share 16 logical processors and 7.4 GB RAM (Docker gets 3.8 GB). Five runs of
60 s per setup; the multiples depend on which baseline view is used. CPU sample is one 45 s window per setup. Single
statement CPU and time are one execution each. The Docker-port explanation is likely, not proven. Data is synthetic.
Cleanup after the work: `docker rm -f perf-lab`; the API processes were stopped.

## Files

| Path | What |
|---|---|
| `perf/load-test.js` | k6 script (same as piece 43) |
| `perf/seed-quotes.sql` | 100,000 rows, 1,000 authors |
| `perf/pool_p99.py` | pools several k6 runs and prints p50, p95, p99 |
| `perf/index-on.sql`, `perf/index-off.sql` | set the index state |
| `perf/results/` | per-run k6 summaries, pooled durations (`*-durations.csv`, one request duration per line) |

## Limits so far

One machine, synthetic data, 5 runs of 60 s per setup, p99 from 500 to a few thousand requests. The CPU sample is one
45 s window.
