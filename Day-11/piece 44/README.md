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
| 2 | Covering index migration, plans before and after, regression test | not started |
| 3 | Measure the fixed setup against the baseline | not started |
| 4 | If the p99 is still short of 10 times: find the next bottleneck with evidence and try one more fix | not started |
| 5 | Final README, full test run | not started |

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
