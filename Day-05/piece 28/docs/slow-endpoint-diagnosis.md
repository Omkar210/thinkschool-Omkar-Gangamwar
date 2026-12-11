# Diagnosing a slow endpoint with traces (Day 5, piece 27)

Goal: prove the observability from pieces 23-25 is useful: introduce a slow operation, find it in
a trace, explain it, fix it, and confirm in a new trace that it is gone.

## 1. The slow operation (commit 1, on purpose)

`GET /api/collections/{id}/quotes` returns a collection's quotes with their text. A collection
stores only quote ids (quotes are a separate aggregate), so the first version looked each one up
with its own query: **an N+1**. I chose it over `Thread.Sleep(1500)` because the assignment calls
it the better option and because it is a mistake people really make.

```csharp
foreach (CollectionItem item in collection.Items)
{
    Quote? quote = await quotes.GetByIdAsync(item.QuoteId, ct);   // one SQL query per item
    ...
}
```

## 2. Finding it in Jaeger

Setup (all local, throwaway): SQL Server and Jaeger in Docker, the API started with
`OTEL_EXPORTER_OTLP_ENDPOINT=http://localhost:4317`. I created 50 quotes, one collection holding
all 50, then called the endpoint 5 times. Jaeger UI is at http://localhost:16686.

![before: 51 SQL spans in a staircase](jaeger-n-plus-1-before.jpg)

What the trace shows: one request span, then 51 SQL spans one after another (the "staircase"). The
first span is the collection (with its items), the other 50 are
`SELECT TOP(1) ... FROM Quotes WHERE IsDeleted = 0 AND Id = @id`.

| | before (5 requests) | after (5 requests; the first was a cold start of a restarted API, 241 ms) |
|---|---|---|
| spans per request | 52 (51 SQL) | 3 (2 SQL) |
| request time | 130-143 ms | 13-17 ms (warm) |
| time inside SQL | 105-123 ms | about 7 ms |

![after: 2 SQL spans](jaeger-n-plus-1-after.jpg)

Numbers come from Jaeger's query API for the exact traces (not estimated). Local SQL Server answers in
about 2 ms; against a database in another data centre each of those 50 round trips would cost
10-50 ms, so the same code would take seconds there. That is why N+1 problems often first appear in
production, not on a laptop.

## 3. The 100-word note

> This trace showed the slow part was not one slow span but 51 database spans, one after another, because the endpoint loaded each quote of the collection with its own query (the N+1 problem): one query for the collection, then one for each of its 50 quotes. Each query took about 2.3 ms, but together they were about 120 of the request's 135 ms. I'd fix it by loading all the quotes with one WHERE Id IN (...) query and putting them back in order in memory. After the fix the same request has 3 spans and takes about 14 ms.

(101 words.)

## 4. The fix (commit 2)

* **Test first:** `TheNumberOfSqlCommands_DoesNotGrowWithTheNumberOfQuotes` counts the SQL commands
  of one request with an EF Core interceptor (`CountingCommandInterceptor`). On the slow version it
  failed: "expected at most 2 SQL commands, got 21" (20 quotes + 1).
* **Fix:** `IQuoteRepository.GetByIdsAsync(ids)` runs `WHERE Id IN (...)` once (EF Core's
  `ids.Contains(q.Id)`). The endpoint then puts the quotes back in the order they were added, using a
  dictionary, because the database may return them in any order. Soft-deleted quotes are still left
  out by the global query filter.
* **Mutation checks:** (1) answer in id order instead of added order: caught by the order test;
  (2) repository loops again: caught by the command-count test.

## 5. Bonus: KQL to find similar endpoints in App Insights

Both queries were run against the real Application Insights resource from piece 25 (they return
rows for the data that is there; no N+1 endpoint was ever sent to Azure).

Slowest endpoints, by 95th percentile:

```kusto
requests
| where timestamp > ago(1h)
| summarize requestCount = count(), p50Ms = percentile(duration, 50), p95Ms = percentile(duration, 95)
    by operation_Name
| where requestCount >= 5
| order by p95Ms desc
```

Endpoints that make many SQL calls per request (the N+1 signature; the join by `operation_Id`
is used because `operation_Name` was empty on the dependency rows in this resource):

```kusto
dependencies
| where timestamp > ago(1h) and type == "SQL"
| summarize sqlCalls = count(), sqlMs = sum(duration) by operation_Id
| join kind=inner (
    requests
    | where timestamp > ago(1h)
    | project operation_Id, endpoint = operation_Name, requestMs = duration
  ) on operation_Id
| where sqlCalls >= 10
| summarize requestCount = count(), avgSqlCalls = avg(sqlCalls), maxSqlCalls = max(sqlCalls),
    avgSqlMs = avg(sqlMs), avgRequestMs = avg(requestMs) by endpoint
| order by avgSqlCalls desc
```

The thresholds (`>= 5` requests, `>= 10` SQL calls) are my choice; with the slow version of this
endpoint, `GET /api/collections/{id:int}/quotes` would show about 51 SQL calls per request.

## 6. Backend concept: the N+1 query problem

*What it is:* 1 query fetches a list, then N more queries fetch something for each row. The cost
grows with the number of rows, and each query pays a network round trip, even though every single
query is fast. Fast spans, slow request: that is why you need a trace (a profiler on one query would
show nothing wrong).

*How to fix it:* load what you need in bulk (`WHERE Id IN (...)`, a `JOIN`, or EF Core
`Include`), then match rows in memory. Other fixes: a cache, or a denormalised column.

*Python comparison:* the same bug as lazy-loading relationships in SQLAlchemy inside a loop;
the fix there is `selectinload` / `joinedload`.

*Where here:* `GET /api/collections/{id}/quotes`. Collections hold only quote ids, so a join is not
possible without crossing an aggregate boundary; the `IN` query keeps the boundary and costs 1 round
trip.

## 7. Interview question

**"An endpoint got slower as the data grew, but no query shows up as slow. What do you check?"**
Count queries per request (a trace, or the EF Core log). Many near-identical fast queries in a
row mean N+1. Fix by batching, prove it with a test that counts queries, and set an alert/KQL on
"SQL calls per request" so it cannot come back unnoticed.

## 8. If this happens to you (playbook)

1. Reproduce with realistic data volume (50 items, not 2).
2. Open the trace of ONE slow request; look at the shape, not only the longest span: a staircase of
   equal spans is N+1; one long span is a slow query (look at its plan); a gap with no spans is work
   in your own code (add a custom span, like `verify-password`).
3. Write a test that fails on the bad shape (query count), then fix.
4. Hit the endpoint again, find the NEW trace, confirm the shape changed.
5. Add a KQL query/alert so you find the next one from production data.

## 9. Limits

* The trace screenshots and numbers come from a laptop with local SQL Server; absolute times will
  differ elsewhere, the shape will not.
* `ids.Contains(...)` with a very large list (thousands) makes a large query. A collection is capped
  at 50 items (`Collection.MaxItems`), so this one is safe.
