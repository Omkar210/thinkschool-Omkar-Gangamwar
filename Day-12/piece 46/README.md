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
| 2 | Dapper handler and a test that its answer equals the EF answer | done |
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

## Phase 2: the Dapper handler

### What changed

| File | Change |
|---|---|
| `QuotesApi/Queries/GetCollectionQuotesDapperHandler.cs` | new. The same query as `GetCollectionQuotesHandler`, with hand-written SQL run by Dapper. Same input (`GetCollectionQuotesQuery`) and same output (`CollectionQuotesResponse`). |
| `QuotesApi/Extensions/InfrastructureServiceExtensions.cs` | the Dapper handler is registered as scoped. No endpoint uses it: it exists for the comparison. |
| `QuotesApi.Tests.Integration/CollectionQuotesDapperTests.cs` | new. 5 tests run both handlers on the same database and compare the answers. |

The SQL (one command, one round trip, parameter `@CollectionId`):

```sql
SELECT c.Id AS CollectionId, c.Name AS CollectionName,
       q.Id AS QuoteId, q.Author AS Author, q.[Text] AS QuoteText
FROM Collections AS c
LEFT JOIN CollectionItems AS i ON i.CollectionId = c.Id
LEFT JOIN Quotes AS q ON q.Id = i.QuoteId AND q.IsDeleted = 0
WHERE c.Id = @CollectionId
ORDER BY i.AddedAt, i.Id
```

It returns one flat row per quote. The C# loop turns the rows into the nested `CollectionQuotesResponse`
(EF did that grouping itself). It uses `_db.Database.GetDbConnection()`, so Dapper and EF share one connection pool.

### Things EF did that the hand-written SQL must do itself

| EF did it for us | In Dapper |
|---|---|
| Soft-delete filter on `Quotes` (global query filter) | `AND q.IsDeleted = 0` is written in the SQL |
| Table and column names from the model | strings; a rename breaks at run time, not at build time |
| Rows to nested object | a loop in C# |
| `SingleOrDefault` semantics (null if no collection) | zero rows means null |

Two details that were easy to get wrong:

- `IsDeleted = 0` sits in the `ON` clause of the `Quotes` join, not in `WHERE`. In `WHERE` it would remove the only row of a
  collection whose quotes are all deleted, and the collection would look like it does not exist.
- The `LEFT JOIN` keeps a collection with no quotes (one row, quote columns `NULL`), so it can be told apart from an unknown collection (zero rows).

### Tests

| Check | Command | Actual result |
|---|---|---|
| Equality tests alone | `dotnet test QuotesApi.Tests.Integration --filter "FullyQualifiedName~CollectionQuotesDapperTests"` | **5 passed** |
| Do they catch a forgotten soft-delete rule? | same command with `AND q.IsDeleted = 0` temporarily removed from the SQL | **2 failed** (`ASoftDeletedQuote_IsLeftOut_ByTheHandWrittenSql`, `AllQuotesDeleted_StillReturnsTheCollectionWithAnEmptyList`), 3 passed; the SQL was restored after |
| Whole solution | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed, 145 integration passed** (140 baseline + 5 new), 0 failed, 0 skipped |

The 5 tests: same quotes in the same order (added out of id order), soft-deleted quote left out, all quotes deleted
(name kept, empty list), empty collection, unknown collection (both return `null`). In each one the EF answer and the Dapper
answer are compared as JSON text, so they must match exactly.

### Limits so far

- No timing yet (phase 3). Nothing here says Dapper is faster.
- The tests prove the two handlers agree on these 5 cases, not on every possible database state.
