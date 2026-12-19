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
| 3 | Timing harness, results, SQL comparison | done |
| 4 | Final README: both implementations, timing table, the rule, concepts, mentor questions | done (PR on request) |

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

## Phase 3: timing and SQL comparison

### The harness

`QuotesApi.Tests.Integration/CollectionQuotesTimingTests.cs`. It is a normal xUnit test that is **skipped unless
`QUOTES_RUN_TIMING=1`**, so the usual test run stays fast (it shows as 1 skipped). It runs alone (its collection disables parallelism).

```powershell
$env:QUOTES_RUN_TIMING = "1"
$env:QUOTES_TIMING_OUT = "<full path of docs\results>"
dotnet test QuotesApi.Tests.Integration -c Release --filter "FullyQualifiedName~CollectionQuotesTimingTests"
```

How it keeps the comparison fair:

- Both answers are checked to be the same JSON before anything is timed.
- A fresh DI scope (a fresh `DbContext`) per call, like a real request. The scope is created before the stopwatch starts, so only `HandleAsync` is timed.
- 300 warm-up calls of each version, so EF has compiled and cached its query and Dapper has cached its row reader.
- EF and Dapper calls are interleaved and the order alternates, so a slow moment hits both.
- 2000 timed calls per version, per collection size, in 3 rounds. Allocation (KB per call) is measured in a separate pass of 500 calls.

### Results (`docs/results/timing-results.md`, Release build, 16 logical processors, SQL Server 2022 in local Docker)

Collection with **5 quotes**:

| Round | Version | mean ms | p50 ms | p95 ms | p99 ms | KB allocated per call |
|---|---|---|---|---|---|---|
| 1 | EF Core | 3.21 | 2.93 | 4.68 | 7.69 | 165.5 |
| 1 | Dapper | 2.61 | 2.42 | 3.74 | 5.57 | 109.2 |
| 2 | EF Core | 2.83 | 2.67 | 3.66 | 4.87 | 165.5 |
| 2 | Dapper | 2.30 | 2.20 | 3.05 | 3.98 | 109.2 |
| 3 | EF Core | 2.73 | 2.60 | 3.54 | 5.06 | 165.5 |
| 3 | Dapper | 2.23 | 2.13 | 2.98 | 3.93 | 109.2 |

Collection with **50 quotes** (the most a collection can hold):

| Round | Version | mean ms | p50 ms | p95 ms | p99 ms | KB allocated per call |
|---|---|---|---|---|---|---|
| 1 | EF Core | 3.18 | 3.00 | 4.09 | 5.69 | 198.1 |
| 1 | Dapper | 3.05 | 2.90 | 3.95 | 5.27 | 128.0 |
| 2 | EF Core | 3.16 | 2.97 | 4.12 | 5.79 | 198.2 |
| 2 | Dapper | 3.05 | 2.87 | 4.00 | 5.47 | 128.0 |
| 3 | EF Core | 3.18 | 3.00 | 4.11 | 5.70 | 198.2 |
| 3 | Dapper | 3.05 | 2.89 | 3.97 | 5.36 | 128.0 |

EF time divided by Dapper time (above 1 means Dapper is faster):

| Quotes | p50 ratio (3 rounds) | p99 ratio (3 rounds) | allocation ratio |
|---|---|---|---|
| 5 | 1.21x, 1.22x, 1.22x | 1.38x, 1.22x, 1.29x | 1.52x |
| 50 | 1.03x, 1.04x, 1.04x | 1.08x, 1.06x, 1.06x | 1.55x |

### What the numbers say

- **Dapper is faster, but by a small amount in this test.** About 0.5 ms (20%) at p50 for 5 quotes, about 0.1 ms (3 to 4%) for 50 quotes. The results repeat closely across the 3 rounds, so this is not noise.
- **Dapper allocates about one third less memory** per call (109 KB against 166 KB, 128 KB against 198 KB). Less allocation means less garbage-collection work under load, which shows up at high request rates more than in one call.
- **Most of each call is the database round trip.** Both versions send one SQL command and spend about 2 to 3 ms on it (a Docker container on the same machine). EF adds only about 0.1 to 0.5 ms of its own work (building the command, tracking-free materialisation, the query cache lookup).
- **The gap shrinks with more rows.** The fixed cost EF pays per call is the same for 5 and 50 quotes, while the row-reading work is a smaller part for both. So the relative gain is largest on small, very frequent queries.

### Limits of these numbers

- Only `HandleAsync` is timed. HTTP, JSON writing and authentication are not measured, and they cost more than the difference between the two versions.
- The database is on the same machine, so network time is close to zero. With a real network round trip of 1 ms or more, the EF-minus-Dapper difference is the same in milliseconds but a smaller share of the total.
- One machine, one query, a quiet database, no load from other clients. Not a load test.
- Dapper allocates less partly because it does not build EF's query pipeline objects; the numbers show that, not which part of EF causes it.

### The two SQL statements

EF Core (captured by the integration test, `docs/results/read-model-sql.txt`):

```sql
SELECT [c1].[Id], [c1].[Name], [s].[Id], [s].[Author], [s].[Text], [s].[Id0]
FROM (
    SELECT TOP(2) [c].[Id], [c].[Name]
    FROM [Collections] AS [c]
    WHERE [c].[Id] = @query_CollectionId
) AS [c1]
LEFT JOIN (
    SELECT [q0].[Id], [q0].[Author], [q0].[Text], [c0].[Id] AS [Id0], [c0].[AddedAt], [c0].[CollectionId]
    FROM [CollectionItems] AS [c0]
    INNER JOIN (
        SELECT [q].[Id], [q].[Author], [q].[Text]
        FROM [Quotes] AS [q]
        WHERE [q].[IsDeleted] = CAST(0 AS bit)
    ) AS [q0] ON [c0].[QuoteId] = [q0].[Id]
) AS [s] ON [c1].[Id] = [s].[CollectionId]
ORDER BY [c1].[Id], [s].[AddedAt], [s].[Id0]
```

Dapper (hand written):

```sql
SELECT c.Id AS CollectionId, c.Name AS CollectionName,
       q.Id AS QuoteId, q.Author AS Author, q.[Text] AS QuoteText
FROM Collections AS c
LEFT JOIN CollectionItems AS i ON i.CollectionId = c.Id
LEFT JOIN Quotes AS q ON q.Id = i.QuoteId AND q.IsDeleted = 0
WHERE c.Id = @CollectionId
ORDER BY i.AddedAt, i.Id
```

| | EF Core | Dapper |
|---|---|---|
| SQL commands per call | 1 (counted by a test) | 1 (one `QueryAsync` call; not counted by a test, because the EF command counter does not see Dapper commands) |
| Shape | `TOP(2)` subquery (how `SingleOrDefault` is translated), nested derived tables | a plain three-table join, easier to read |
| Columns read | 6 | 5 |
| Soft-delete rule | added automatically (`IsDeleted = CAST(0 AS bit)`) | written by hand in the `ON` clause |
| Parameter | `@query_CollectionId` | `@CollectionId` |
| Result rows | one flat row per quote (EF groups them) | one flat row per quote (a C# loop groups them) |

The two statements read the same data in the same order. The Dapper one is shorter, but the speed difference above is
mostly not the SQL text: the database does about the same work for both. The difference is on the .NET side.

### Tests

| Check | Command | Actual result |
|---|---|---|
| Timing harness alone | see above | **passed** (2 m 11 s), wrote `docs/results/timing-results.md` |
| Whole solution, harness off | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed; 145 integration passed, 1 skipped (the timing harness), 0 failed** |

## The exercise answer in one place

### Implementation 1: EF Core (`QuotesApi/Queries/GetCollectionQuotesHandler.cs`)

```csharp
public async Task<CollectionQuotesResponse?> HandleAsync(GetCollectionQuotesQuery query, CancellationToken ct)
{
    var page = await _db.Collections
        .AsNoTracking()
        .Where(collection => collection.Id == query.CollectionId)
        .Select(collection => new
        {
            collection.Id,
            collection.Name,
            Quotes = (
                from item in collection.Items
                join quote in _db.Quotes on item.QuoteId equals quote.Id
                orderby item.AddedAt, EF.Property<int>(item, "Id")
                select new QuoteResponse(quote.Id, quote.Author, quote.Text)).ToList()
        })
        .SingleOrDefaultAsync(ct);

    if (page is null)
        return null;

    return new CollectionQuotesResponse(page.Id, page.Name, page.Quotes);
}
```

### Implementation 2: Dapper (`QuotesApi/Queries/GetCollectionQuotesDapperHandler.cs`)

```csharp
private const string Sql = """
    SELECT c.Id AS CollectionId, c.Name AS CollectionName,
           q.Id AS QuoteId, q.Author AS Author, q.[Text] AS QuoteText
    FROM Collections AS c
    LEFT JOIN CollectionItems AS i ON i.CollectionId = c.Id
    LEFT JOIN Quotes AS q ON q.Id = i.QuoteId AND q.IsDeleted = 0
    WHERE c.Id = @CollectionId
    ORDER BY i.AddedAt, i.Id
    """;

public async Task<CollectionQuotesResponse?> HandleAsync(GetCollectionQuotesQuery query, CancellationToken ct)
{
    var connection = _db.Database.GetDbConnection();

    var command = new CommandDefinition(Sql, new { query.CollectionId }, cancellationToken: ct);
    IEnumerable<Row> rows = await connection.QueryAsync<Row>(command);

    Row? first = null;
    var quotes = new List<QuoteResponse>();
    foreach (Row row in rows)
    {
        first ??= row;

        if (row.QuoteId is null)
            continue; // collection with no quotes, or a soft-deleted quote

        quotes.Add(new QuoteResponse(row.QuoteId.Value, row.Author!, row.QuoteText!));
    }

    if (first is null)
        return null;

    return new CollectionQuotesResponse(first.CollectionId, first.CollectionName, quotes);
}
```

Both return the same `CollectionQuotesResponse`. 5 integration tests compare their answers as JSON (order, soft-deleted quote, all
quotes deleted, empty collection, unknown collection).

### Timing comparison (Release, SQL Server 2022 in local Docker, 2000 timed calls per version per round, 3 rounds)

| Quotes | Version | p50 ms | p99 ms | KB allocated per call |
|---|---|---|---|---|
| 5 | EF Core | 2.60 to 2.93 | 4.87 to 7.69 | 165.5 |
| 5 | Dapper | 2.13 to 2.42 | 3.93 to 5.57 | 109.2 |
| 50 | EF Core | 2.97 to 3.00 | 5.69 to 5.79 | 198.1 |
| 50 | Dapper | 2.87 to 2.90 | 5.27 to 5.47 | 128.0 |

Dapper was faster in all 3 rounds: 1.21x to 1.22x at p50 for 5 quotes, 1.03x to 1.04x for 50 quotes, with about one third less
memory allocated. In absolute terms that is about 0.5 ms and 0.1 ms per call. Full tables: `docs/results/timing-results.md`.

### My rule for a teammate: Dapper or EF

Use EF Core by default, and drop to Dapper only for a read path that you have measured and that meets all of these
conditions: it is read-only (no change tracking or saving needed), it is hot enough that a fixed cost of about 0.1 to 0.5 ms
and about one third more memory per call matters (thousands of calls per second, or a tight latency budget), a profile or trace
shows the .NET side of the call and not the database as the cost, and you can pay for what EF did for you: write the soft-delete
filter and the column names by hand, add a test that proves the Dapper answer equals the EF answer, and accept that a renamed
column now fails at run time. Also drop to Dapper when the SQL you need (window functions, CTEs, hints, bulk reads) is awkward to
express in LINQ. For this collection page the measured gain was small, because one database round trip of 2 to 3 ms dominates,
so I would keep EF here; the first fix for a slow endpoint is still the SQL and the indexes (the N+1 and covering index work in
pieces 43 and 44 gave 10x, this gives 1.2x), and Dapper comes after those.

## Concepts, in plain words

- **ORM (Object-Relational Mapper):** EF Core translates C# (LINQ) into SQL, tracks changes, and builds objects from rows.
  That convenience costs a little time and memory on every call.
- **Micro-ORM:** Dapper only runs SQL you write and maps rows to objects by column name. It has no change tracker, no LINQ
  translation, no model, so it does less work per call and gives you less help.
- **Global query filter:** an EF rule applied to every query on an entity (here `NOT IsDeleted` on `Quotes`). Dapper does not see it.
  Whoever writes raw SQL must repeat the rule. This is the main safety risk of dropping to Dapper.
- **Parameterised query:** the value travels separately from the SQL text (`@CollectionId`), so it cannot change the SQL. Both versions do this.
- **Flat rows to a nested object:** SQL returns a table; the screen wants "collection with a list of quotes". EF groups the
  rows itself, with Dapper you write the loop.
- **Warm-up:** the first calls pay one-time costs (compiling the EF query, JIT compiling code). A fair timing ignores them.
- **Percentiles:** p50 is the typical call, p99 is the slowest 1 in 100. Averages hide slow calls, so report percentiles.
- **LEFT JOIN with the filter in `ON`:** a filter on the right-hand table in `WHERE` turns a LEFT JOIN into an inner join and
  loses rows; in `ON` it only decides which right-hand rows match.

Python comparison: EF Core is like SQLAlchemy ORM (models, sessions, change tracking), Dapper is like running
`cursor.execute(sql, params)` (or SQLAlchemy `text()`) and turning each row into a Pydantic model by hand. The same advice applies:
use the ORM until a profile shows the ORM layer is the cost.

## What if I change X

| Change | Expected effect | Basis |
|---|---|---|
| Remove `AND q.IsDeleted = 0` from the Dapper SQL | deleted quotes appear; 2 of the 5 equality tests fail | measured in phase 2 |
| Move `IsDeleted = 0` from `ON` to `WHERE` | a collection whose quotes are all deleted looks unknown (null instead of an empty list); the "all quotes deleted" test fails | reasoned from the SQL, covered by a test, not run as a mutation |
| Database on another machine (1 ms network) | both versions get about 1 ms slower; the difference in milliseconds stays about the same, so the percentage gain shrinks | reasoned, not measured |
| Many more rows per collection | the share of time in the library shrinks, the gain tends toward the 3 to 4% seen at 50 quotes | partly measured (5 against 50) |
| Rename the column `Text` | the Dapper handler fails at run time; the EF handler fails at build time (or is fixed by the migration) | reasoned |
| Use Dapper for writes | you lose change tracking, the version check (optimistic concurrency) and the aggregate rules unless you rewrite them | reasoned, not tried |

## Playbook: when an endpoint is slow, in this order

1. Measure first (trace, `Stopwatch`, k6), do not guess.
2. Count the SQL commands. More than one per request for a list is an N+1: fix that (piece 43).
3. Look at the plan and indexes (piece 44, covering index): this gave 10x.
4. Project only the needed columns with `Select` and use `AsNoTracking` for reads (piece 42, piece 45).
5. Only then consider Dapper for that one query, with an equality test against the EF version.
6. Write down the measured gain. If it is under about 10%, keep EF.

## Mentor review questions, with short answers

1. **Why did you compare against the EF handler on the same connection?** Same pool and same database, so the numbers show the query code, not different setup.
2. **Why is the gain so small?** Both send one SQL command and the database round trip (2 to 3 ms) dominates. EF adds only about 0.1 to 0.5 ms.
3. **What is the biggest risk of the Dapper version?** Raw SQL skips the soft-delete filter, so a forgotten `IsDeleted = 0` leaks deleted data.
4. **Is allocation a better reason than speed here?** Possibly: one third less memory per call lowers garbage-collection pressure under load. I did not measure GC pauses.
5. **What did you not measure?** HTTP, JSON, authentication, a remote database, many concurrent clients, GC pauses. This is a single-thread, one-machine measurement.

## Quiz (answers can wait)

1. Why must the Dapper SQL contain `IsDeleted = 0` while the EF query does not?
2. Why is the `IsDeleted` test in the `ON` clause and not in `WHERE`?
3. Why are EF and Dapper calls interleaved and not run as two blocks?
4. What does the p99 column tell you that the mean does not?
5. A teammate wants Dapper for a `POST` that creates an order. What do you ask?

## Limits

- One query, one machine, Docker SQL Server on the same host, single caller at a time. The results show the direction and the size
  of the .NET-side difference, not production latency.
- The Dapper handler is not served by any endpoint. Nothing in the app changed behaviour.
- Dapper added one NuGet package (2.1.100), approved before it was added.
- Single-command count: EF was counted by a test; Dapper is one `QueryAsync` call by construction, not counted by a test.

## Phase 4: final results log

| Check | Command | Actual result |
|---|---|---|
| Whole solution, harness off (last run, after phase 3; phase 4 changed only this README) | `dotnet test QuotesApi.slnx -c Release` | **255 unit passed; 145 integration passed, 1 skipped (timing harness), 0 failed** |
| Timing harness | `QUOTES_RUN_TIMING=1`, filter `CollectionQuotesTimingTests` | passed, results in `docs/results/timing-results.md` |
| Not run | load test over HTTP, other databases, GC pause measurement, BenchmarkDotNet | |
