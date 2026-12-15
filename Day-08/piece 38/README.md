# Day 8: covering indexes and included columns (piece 38)

**Task:** take a query that does a Key Lookup, add an index with `INCLUDE`d columns to eliminate the lookup, and prove it from the execution plan: the before plan showing the lookup, the index with `INCLUDE`, the after plan with the lookup gone, and the logical-reads delta.

This piece is separate from piece 37 (clustered vs non-clustered indexes in general). Here the table already has a clustered primary key and one plain `Author` index, and the whole piece is about the Key Lookup and how `INCLUDE` removes it.

## Files

| File | What it does |
|---|---|
| [01-schema-and-data.sql](01-schema-and-data.sql) | Creates the scratch `CoverLab` database and `dbo.QuotesCov` with 100,000 generated rows, a clustered primary key and a plain index on `Author` |
| [02-before.sql](02-before.sql) | Runs the query, prints its logical reads and its actual plan as a table (the "before") |
| [03-include-index.sql](03-include-index.sql) | Rebuilds the index with `INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)` |
| [04-after.sql](04-after.sql) | Creates the helper `dbo.ShowPlan`, then runs the same query again (the "after") |
| [05-experiments.sql](05-experiments.sql) | Three experiments: a partial `INCLUDE`, filtering on an included column, and covering a wide column |

## Important assumption: real versus lab-only

- `dbo.QuotesCov` has the same columns as your real `Quotes` table, plus a lab-only `CreatedAtUtc`. The real table has no date column.
- The real table's only index is the `Id` primary key. No index on `Author` exists there, and no C# or EF Core migration was changed. This is a scratch lab.

## How to run it

Requires Docker Desktop and SQL Server 2019 or later (the plan is read back with `sys.dm_exec_query_plan_stats`). The password is a throwaway for a local container; never reuse it anywhere real.

```powershell
docker run -d --name cover-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14334:1433 mcr.microsoft.com/mssql/server:2022-latest
```

After about 20 seconds, copy each script in and run them in order. For each file `NN` in `01`, `02`, `03`, `04`, `05`:

```powershell
docker cp "NN-name.sql" cover-lab:/tmp/NN.sql
docker exec cover-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -w 300 -i /tmp/NN.sql
```

Clean up with `docker rm -f cover-lab`.

## The query and the before plan

```sql
SELECT Id, OwnerId, CreatedAtUtc
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
```

`Author 0042` has exactly 50 rows. The existing index holds only `Author` (plus `Id`, the clustered key). The query also needs `OwnerId`, `CreatedAtUtc` and `IsDeleted`.

Logical reads: **166**. Actual plan, one row per operator:

| NodeId | Operator | Index | Executions | Rows | Columns returned |
|---|---|---|---|---|---|
| 0 | Nested Loops | | 1 | 50 | Id OwnerId CreatedAtUtc |
| 2 | Index Seek | `IX_QuotesCov_Author` | 1 | 50 | Id |
| 4 | **Key Lookup (clustered)** | `PK_QuotesCov` | **50** | 50 | **OwnerId CreatedAtUtc** |

The seek finds the 50 rows cheaply, but the index lacks the other columns, so the Key Lookup ran once per row, 50 times. Almost all of the 166 reads are the lookups (about 3 pages each, about 162 in total, against about 4 for the seek). The lookup's "columns returned" names exactly what the index was missing.

## The index with INCLUDE

```sql
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author
    ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)
WITH (DROP_EXISTING = ON);
```

`Author` stays the key, so the seek still works. `OwnerId` and `CreatedAtUtc` are in the SELECT list and `IsDeleted` is in the WHERE clause, so all three are included. `Id` is already at the leaf as the clustered key.

## The after plan and the reads delta

Logical reads: **4**.

| NodeId | Operator | Index | Executions | Rows | Columns returned |
|---|---|---|---|---|---|
| 0 | **Index Seek** | `IX_QuotesCov_Author` | 1 | 50 | Id OwnerId CreatedAtUtc |

There is no Key Lookup row and no Nested Loops: one Index Seek returns every column the query needs.

| | Before | After | Change |
|---|---|---|---|
| Logical reads | 166 | 4 | -162 (about 41 times fewer) |
| Key Lookups | 50 | 0 | removed |
| `IX_QuotesCov_Author` size (8 KB pages) | 481 | 842 | +361 (+75%) |

The 481 is the page count printed by `01-schema-and-data.sql` in my verification run. The 842 is from your run of `03-include-index.sql`.

## Experiments: when covering fails or costs

| Experiment | Reads | What happens |
|---|---|---|
| E1: `INCLUDE (OwnerId, CreatedAtUtc)`, `IsDeleted` left out | 166 | The Key Lookup comes back (50 executions) even though the SELECT list is covered: `IsDeleted` is needed for the WHERE predicate. A predicate column counts like an output column |
| E2: `WHERE OwnerId = 'local:42'` (an included column) | 826 | Index **Scan**, not a seek: included columns are stored at the leaf but are not sorted. Still far cheaper than scanning the table (4,129 pages) |
| E3a: query also needs `[Text]`, not included | 166 | Key Lookup again, now fetching `Text` |
| E3b: `[Text]` added to `INCLUDE` | 7 | Lookup gone, but the index grows from 842 to **4,050 pages**, nearly the size of the table (4,129) |

## Backend concept

**Key Lookup:** a non-clustered index leaf holds its key columns plus the clustered key. When the query needs any other column, SQL Server makes one trip per matching row into the clustered index, about 3 page reads each. Cost grows with the number of rows matched.

**Covering index:** an index that holds every column the query touches, in the SELECT list, WHERE, JOIN and ORDER BY. The query is answered from the index alone, and the plan has no Key Lookup. Covering is **per query**, not per index.

**Key columns versus `INCLUDE` columns:** key columns define the sort order and are what you can seek on. `INCLUDE` columns ride along at the leaf only. They make covering possible without affecting the sort order or widening the upper levels of the index, but you cannot seek on them.

**The trade-off:** every included column is stored a second time and must be kept in step on every insert and update. Covering a small, hot query is cheap; covering a wide column such as `Text` nearly duplicates the table.

**Python comparison.** The index is a `dict` mapping `author` to a list of row positions in a big list. Without `INCLUDE`, each hit needs a second lookup in the big list for the other fields. With `INCLUDE`, the dict stores `author` to `(id, owner, created, is_deleted)` tuples directly: no second lookup, but a bigger dict that you must update on every write.

## Where it applies in this repo

- `QuotesDbContext` indexes only the `Id` primary key. A "quotes by author" list would scan the table; a plain `Author` index would still pay a Key Lookup for every other column the endpoint returns.
- In EF Core the same index is written `HasIndex(q => q.Author).IncludeProperties(q => new { q.OwnerId, q.IsDeleted })` (a SQL Server provider feature), followed by a migration that is reviewed before it is applied. Not done in this piece.
- The soft-delete filter adds `IsDeleted = 0` to every query, so `IsDeleted` is a predicate column that a covering index for quote queries must include.

## What if I change X

| Change | Effect |
|---|---|
| Query selects one more column (for example `Text`) | The index no longer covers it; the Key Lookup returns |
| Leave `IsDeleted` out of `INCLUDE` | The lookup returns, to test the WHERE predicate (E1) |
| Put `OwnerId` in the key instead of `INCLUDE` | Filtering by `OwnerId` could seek, but every insert must place the row by `OwnerId` too, and the sort order changes |
| Filter on an included column only | Index scan of the whole index, not a seek (E2) |
| Include `Text` | Lookup gone but the index is almost as large as the table (E3) |
| Many more matching rows (a hot author) | Lookups multiply; the optimizer may drop the index and scan |

## Interview questions

**What is a covering index?** An index that contains every column a query needs, so the query is answered from the index with no Key Lookup. It is a property of one query and one index together.

**Key column or `INCLUDE` column?** Key columns determine sort order and enable seeks. `INCLUDE` columns are stored only at the leaf, to cover queries without changing the sort order or the index's upper levels.

**How do you prove a lookup is gone?** Read the actual plan: the Key Lookup operator is absent, and the logical reads drop (166 to 4 here). Do not trust the reads alone; confirm the operator.

**Why not `INCLUDE` every column?** Each included column is stored twice and updated on every write. Including the wide `Text` column grew the index from 842 to 4,050 pages.

**Why did the lookup stay when only the WHERE clause used a missing column?** A column needed to test a predicate must be available too. In E1, `IsDeleted` was missing from the index, so SQL Server went back to the table for it.

## Playbook: a query shows a Key Lookup

1. Get the actual plan and `SET STATISTICS IO ON` reads. Note the Key Lookup's executions and the columns it fetches.
2. Check how many rows match. A lookup on a handful of rows is cheap; thousands of lookups are a real cost.
3. Add the missing SELECT-list and WHERE columns to `INCLUDE`; keep the filter column as the key.
4. Do not include wide columns (`nvarchar(1000)`, `max` types) unless the query is hot enough to justify it.
5. Re-measure: confirm the Key Lookup operator is gone and compare reads and index size.
6. Count the write cost: more included columns means more work per insert and update.

## Check your understanding

Answer in your own words, then we review before moving on.

1. Why did the Key Lookup run exactly 50 times, and why does it account for almost all of the 166 reads?
2. In E1 the SELECT list was fully covered, yet the lookup returned. Why?
3. Why did `WHERE OwnerId = ...` scan the index (826 reads) instead of seeking, when `OwnerId` is in the index?
4. After adding `Text` to `INCLUDE`, reads fell to 7 but the index grew to 4,050 pages. When is that a good trade, and when is it bad?
5. Why is "covering" a property of a query and an index together, not of the index alone?

## Limitations

- The plan is read back as a table of operators from the last actual plan (`sys.dm_exec_query_plan_stats`), not as a graphical `.sqlplan`. In SSMS you can see the same picture by pressing Ctrl+M (Include Actual Execution Plan) and running `02-before.sql`'s query.
- One local container, one machine: reads are exact and repeatable, any timing would not be.
- `CreatedAtUtc` and the generated data are lab-only; real rows and text lengths will change the page counts.
- The `DISTINCT` in the plan query is a workaround for a duplicate row the batch can leave in `sys.dm_exec_query_stats`.
- Only a read query was measured; the write-side cost of the extra included columns was not measured in this piece (piece 37 measured it for whole indexes).
- No index was added to the real database.
