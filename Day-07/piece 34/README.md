# Day 7: Joins and CTEs at depth (piece 34)

**Task:** in one statement, return each author with their quote count and their most-recent quote, using a CTE and no correlated subquery in the `SELECT`.

## The answer

Query B, in [03-join-and-correlated-versions.sql](03-join-and-correlated-versions.sql):

```sql
WITH QuoteStats AS
(
    SELECT Author, COUNT(*) AS QuoteCount, MAX(Id) AS LatestQuoteId
    FROM dbo.Quotes
    WHERE IsDeleted = 0
    GROUP BY Author
)
SELECT s.Author, s.QuoteCount, s.LatestQuoteId, q.[Text] AS LatestQuoteText
FROM QuoteStats AS s
INNER JOIN dbo.Quotes AS q ON q.Id = s.LatestQuoteId
ORDER BY s.Author;
```

Query A ([02-authors-latest-quote-cte.sql](02-authors-latest-quote-cte.sql)) is the window-function version. It returns the same rows. B is the recommendation because it was cheaper on CPU in the measurement below.

## What the real schema forced

Found by reading `QuotesDbContext.cs` before writing any SQL:

1. **There is no Authors table.** `Author` is a text column, so "each author" is `GROUP BY Author`.
2. **There is no created-at column.** "Most recent" uses the identity `Id` as a proxy, because it only ever increases. Adding `CreatedAtUtc` would need a migration, which this exercise does not need. If Quotes ever get imported or back-filled with old Ids, this proxy breaks.
3. **Soft delete.** EF Core adds `WHERE NOT IsDeleted` to LINQ queries automatically. Raw SQL does not, so every query here filters `IsDeleted = 0` by hand.

## How to run it

Requires Docker Desktop. The password below is a throwaway for a local container; never reuse it anywhere real.

```powershell
docker run -d --name joins-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14333:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Then run the files in order, inside the container (wait ~20 seconds after start):

```powershell
foreach ($f in "01-schema-and-seed","02-authors-latest-quote-cte","03-join-and-correlated-versions","04-benchmark","05-join-drills") {
  docker cp "$f.sql" joins-lab:/tmp/$f.sql
  docker exec joins-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -i /tmp/$f.sql
}
```

Clean up with `docker rm -f joins-lab`.

## Results on the seed data

Expected output of A and B (identical):

| Author | QuoteCount | LatestQuoteId | Latest text |
|---|---|---|---|
| Ada Lovelace | 1 | 6 | That brain of mine is something more than merely mortal. |
| Lao Tzu | 2 | 10 | Knowing others is wisdom; knowing yourself is enlightenment. |
| Marcus Aurelius | 3 | 9 | Waste no more time arguing what a good man should be. |
| Seneca | 3 | 11 | Difficulties strengthen the mind, as labor does the body. |

The seed contains traps on purpose. Removing `IsDeleted = 0` brings Epictetus (all quotes deleted) back and makes Marcus show count 4 with a deleted quote as "latest". Nothing errors; the numbers are just wrong.

## Measurement (200,000 rows, 5,000 authors, `04-benchmark.sql`)

Single run each, warm cache, parallel plans. Logical reads are the stable number; CPU is summed over parallel threads. Graphical execution plans were not captured, only `STATISTICS IO, TIME`. All three returned the same 4,500 rows.

| Query | Reads (no index) | CPU (no index) | Reads (index) | CPU (index) |
|---|---|---|---|---|
| A: window CTE | 2,053 | 2,521 ms | 2,053 | 2,228 ms |
| B: CTE + join | 4,106 | 664 ms | 3,042 | 642 ms |
| C: correlated | 308,216 | 8,725 ms | 43,732 | 747 ms |

Index used: `(Author, Id) INCLUDE (IsDeleted)`. The real schema has only the `Id` primary key.

## Backend concept

**Set-based vs row-by-row.** A relational database is fastest when you describe the whole result and let it process all rows in bulk. A correlated subquery in the `SELECT` says "for this outer row, go run another query", so the work repeats once per outer row. It is the N+1 problem you fixed in piece 27, one layer lower, inside the database instead of between the API and the database.

**CTE** (`WITH name AS (...)`): a named result you can use in the statement that follows. It is mostly for readability; SQL Server usually inlines it like a view, so it does not by itself make a query faster. What it gave us here is a place to compute counts and ranks before filtering on them, because a `WHERE` cannot see a window function in its own `SELECT`.

**Join types:** INNER keeps only matching rows. LEFT keeps every left row and fills NULLs where nothing matches. CROSS pairs every row with every row. See [05-join-drills.sql](05-join-drills.sql) for each on this data.

**Recursive CTE:** an anchor query plus a member that refers to the CTE itself, repeated until it returns nothing. T-SQL does not allow aggregates, `TOP`, `DISTINCT` or subqueries in the recursive member, so you number rows in a normal CTE first and recurse along the numbers. `OPTION (MAXRECURSION n)` stops runaway loops.

**Python comparison:** B is `counts = df.groupby("author").agg(count=("id","size"), latest=("id","max"))` followed by `counts.merge(df, left_on="latest", right_on="id")`. A is `df.assign(rank=df.groupby("author").id.rank(ascending=False))` then keeping rank 1.

## Where it applies in this repo

- `QuotesDbContext.cs`: `HasQueryFilter(q => !q.IsDeleted)` is the reason raw SQL needs its own filter.
- Piece 27 (the collection N+1 fix): same disease, different layer.
- Any "latest X per group" report: latest order per customer, latest login per user.

## What if I change X

| Change | Effect |
|---|---|
| Remove `WHERE IsDeleted = 0` | Deleted quotes are counted and can win "latest". Silent wrong answer. |
| `ORDER BY Text DESC` instead of `Id DESC` | Latest becomes the alphabetically last quote. Wrong for Lao Tzu. |
| Use LEFT JOIN in B | Same rows. Every MAX(Id) exists, so nothing is unmatched. Harmless but misleading. |
| Put `IsDeleted = 0` in WHERE of a LEFT JOIN drill | The LEFT JOIN silently becomes an INNER JOIN (drill 1). |
| `COUNT(*)` instead of `COUNT(q.Id)` after a LEFT JOIN | A zero-quote author shows 1, because the NULL row is still a row. |
| Order by a non-unique column in A | `ROW_NUMBER` picks a tied row arbitrarily. Add `Id` as a tie-breaker. |

## Interview questions

**Why is a correlated subquery in the SELECT slow?**
It can run once per outer row, so reads grow with rows times the cost of the inner lookup. On 200,000 rows without an index it read 308,216 pages against 4,106 for the join. An index shrank the reads but the query still did about 9,000 seeks.

**CTE or temp table?**
A CTE is just a named piece of one statement and is not materialized by default, so referencing it twice may run it twice. A temp table stores the result and can be indexed, which helps when the intermediate result is reused or large. For one use, a CTE reads better.

**Window function or GROUP BY plus join?**
A window function keeps every row and adds a computed column, which is why you can rank and count in one pass. GROUP BY collapses rows, so you join back to recover other columns. Neither wins automatically: here the join was cheaper on CPU, the window version read fewer pages.

**What does a LEFT JOIN do when the filter is in WHERE?**
It removes the NULL-extended rows, which turns the LEFT JOIN into an INNER JOIN. Put filters on the right table in the ON clause.

**Your query is slow in production. What do you do?**
Reproduce on realistic data, read the actual plan, compare logical reads and CPU (not only elapsed time), check for a missing index, change one thing, and measure again.

## Playbook: a report is slow

1. Capture the exact SQL (EF: log it; Application Insights: dependency telemetry).
2. Run it with `SET STATISTICS IO, TIME ON` and look at logical reads first.
3. Look for a table scan, a key lookup repeated thousands of times, or a subquery with `Scan count` in the thousands.
4. Check for N+1: many near-identical queries in one request.
5. Fix the shape (set-based rewrite) before adding an index; add the index if the plan still scans.
6. Verify the new query returns identical rows (the benchmark does this with `EXCEPT`) before trusting the speed-up.

## Check your understanding

Answer in your own words, then tell me and we review before moving on.

1. Why can't the `WHERE RecencyRank = 1` go inside the CTE in query A?
2. Why does query B use INNER JOIN, and could it ever lose an author?
3. If a new author's only quote is soft-deleted, what do A, B and the LEFT JOIN drill return for them?
4. Why can't the recursive member use `MAX()`?
5. `Id` is unique, so A never ties. If "most recent" used a `CreatedAt` column that can tie, what would you change in A?

## Limitations

- "Most recent" is the highest `Id`, not a timestamp (see above).
- The benchmark is one run per query on one machine; treat the ranking as indicative.
- No execution-plan screenshots were captured.
- The drills use a derived author list because no Authors table exists.
- No C# or API code changed in this piece.
