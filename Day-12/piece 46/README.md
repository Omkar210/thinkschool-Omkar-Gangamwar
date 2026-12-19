# Day 12, piece 46: when to reach for Dapper

## Assignment

"EF is the default; Dapper earns its place on hot read paths. Reimplement your fastest-needed read query with Dapper,
compare the SQL + timing to the EF version, and write the rule you'd give a teammate for when to drop to Dapper."

Exercise: paste both implementations, the timing comparison, and a one-paragraph rule for Dapper vs EF.

## Approved design

| Item | Decision |
|---|---|
| Base | `Day-12/piece 46/` is a copy of `Day-12/piece 45/` (Quotes API with the CQRS-lite Collections read side), without `bin`, `obj` and its README |
| Query to compare | the collection page read: `GetCollectionQuotesHandler` (EF Core projection, 1 SQL command) against a Dapper handler that returns the same `CollectionQuotesResponse` |
| Package | `Dapper` 2.1.100 added to `QuotesApi` only (approved by the user). No other package. |
| Timing | a stopwatch harness in the integration test project, against the real SQL Server container: warm-up, many runs per version, report mean, p50, p95, p99, plus memory allocated per call. No BenchmarkDotNet. |
| Fairness | same database, same collection, same connection pool, same order of runs repeated, results of both compared for equality first |
| Not building | a switch that serves Dapper in production, a repository abstraction, MediatR |

## Status

| Phase | What | Status |
|---|---|---|
| 1 | Scaffold from piece 45, add Dapper, baseline tests | done |
| 2 | Dapper handler and a test that its answer equals the EF answer | not started |
| 3 | Timing harness, results, SQL comparison | not started |
| 4 | Final README: both implementations, timing table, the rule, concepts, mentor questions | not started |

## Phase 1: scaffold and baseline

- Copied `Day-12/piece 45` to `Day-12/piece 46` (no `bin`, `obj`, README).
- `dotnet add QuotesApi\QuotesApi.csproj package Dapper` installed **Dapper 2.1.100** from nuget.org. It is the only change to the code base so far.
- Baseline with Dapper referenced but unused: `dotnet test QuotesApi.slnx -c Release`

| Suite | Actual result |
|---|---|
| Unit | **255 passed**, 0 failed, 0 skipped |
| Integration | **140 passed**, 0 failed, 0 skipped (3 m 10 s, SQL Server 2022 in Testcontainers) |

These numbers are the same as the end of piece 45, so adding the package changed nothing.
