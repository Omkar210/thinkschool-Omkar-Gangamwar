# Day 8: clustered vs non-clustered indexes (piece 37)

**Task:** on a table of about 100,000 generated rows, create one clustered and two non-clustered indexes. Use `SET STATISTICS IO ON` and the actual execution plan to show the logical reads before and after each index, and note the write-side cost.

## Files

| File | What it does |
|---|---|
| [01-schema-and-data.sql](01-schema-and-data.sql) | Creates the scratch `IndexLab` database and a 100,000-row heap `dbo.QuotesIdx` |
| [queries.sql](queries.sql) | The five queries measured after every step (`plan=OFF` for reads, `plan=ON` for the plan XML) |
| [02-clustered-index.sql](02-clustered-index.sql) | Clustered index (primary key on `Id`) |
| [03-author-index.sql](03-author-index.sql) | Non-clustered index on `Author` |
| [04-author-index-covering.sql](04-author-index-covering.sql) | Same index rebuilt with `INCLUDE (CreatedAtUtc)` so it covers a query |
| [05-owner-index.sql](05-owner-index.sql) | Second non-clustered index on `(OwnerId, CreatedAtUtc DESC)` |
| [06-write-cost.sql](06-write-cost.sql) | Inserts 20,000 rows under three index set-ups and measures the cost |
| [plans/](plans/) | The actual execution plans (XML, `.sqlplan`), one file per step and query |

## Important assumption: real versus lab-only

- `dbo.QuotesIdx` has the same columns as your real `Quotes` table, plus a lab-only `CreatedAtUtc`. The real table has no date column; it is here so "latest N for an owner" has something to sort by.
- The real table's only index today is the `Id` primary key (clustered by default). This lab shows what the real table lacks for queries by author or by owner.
- No C# changed, and no EF Core migration was made. Adding these indexes to the real database would need a migration, a review, and care on the deployed Azure database.

## How to run it

Requires Docker Desktop. The password is a throwaway for a local container; never reuse it anywhere real.

```powershell
docker run -d --name joins-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14333:1433 mcr.microsoft.com/mssql/server:2022-latest
```

After about 20 seconds, run the scripts in order. After each of steps 01 to 05, run `queries.sql` to measure:

```powershell
docker cp "01-schema-and-data.sql" joins-lab:/tmp/01.sql
docker exec joins-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -i /tmp/01.sql
docker cp "queries.sql" joins-lab:/tmp/queries.sql
docker exec joins-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -v plan=OFF -i /tmp/queries.sql
```

Use `-v plan=ON` (and drop `-W`) to also get the actual plan as XML. Clean up with `docker rm -f joins-lab`. In Git Bash set `MSYS_NO_PATHCONV=1` first.

## The index DDL

```sql
-- Clustered: the table itself becomes a B-tree sorted by Id
ALTER TABLE dbo.QuotesIdx ADD CONSTRAINT PK_QuotesIdx PRIMARY KEY CLUSTERED (Id);

-- Non-clustered 1: by author (first plain, then covering)
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx (Author);
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx (Author) INCLUDE (CreatedAtUtc)
WITH (DROP_EXISTING = ON);

-- Non-clustered 2: latest quotes of an owner
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Owner_Created ON dbo.QuotesIdx (OwnerId, CreatedAtUtc DESC);
```

## The queries, the index each uses, and logical reads

All queries use `OPTION (MAXDOP 1)` so plans are single-threaded and comparable. Reads come from `SET STATISTICS IO ON`; the operators come from the actual plan XML.

| Query | Index it uses | Heap | + Clustered | + Author | + Author INCLUDE | + Owner (final) |
|---|---|---|---|---|---|---|
| Q1: `WHERE Id = 77777` | Clustered | 4,121 | **3** | 3 | 3 | 3 |
| Q2: author `= 'Author 0042'`, all columns | Author (plus Key Lookup) | 4,121 | 4,146 | **166** | 167 | 167 |
| Q2b: same author, only `Id, Author, CreatedAtUtc` | Author (covering after INCLUDE) | 4,121 | 4,146 | 166 | **5** | 5 |
| Q3: top 20 newest for one owner | Owner_Created (plus Key Lookup) | 4,121 | 4,146 | 4,146 | 4,146 | **71** |
| Q4: the hot author, 20,000 rows | Author (covering) | 4,121 | 4,146 | 4,146 (scan) | **133** | 135 |

Plan operators at each step:
- **Heap:** Table Scan for every query; Q3 adds a Sort.
- **Clustered:** Q1 becomes a Clustered Index Seek; the others become Clustered Index Scans.
- **Author index:** Q2 and Q2b use Index Seek, Nested Loops and Clustered Index Seek (the Key Lookup). Q4 still scans: the optimizer judged 20,000 lookups more expensive.
- **Author INCLUDE:** Q2b and Q4 become a plain Index Seek (covered). Q2 still needs the lookup for `Text`.
- **Owner index:** Q3 becomes Index Seek, Key Lookup and Top, with no Sort.

Index sizes (8 KB pages): heap 4,122 (32.2 MB); clustered 4,162; Author 498, then 596 with INCLUDE; Owner 528. After the final rebuild: 4,163, 595 and 527. Reads can differ by a page or two between a fresh build and a rebuild (Q4 was 133, then 135).

## The write-side cost

Inserting 20,000 rows, run three times per set-up and rolled back each time. Log volume is the stable measure; the milliseconds vary between runs on this laptop container and are indicative only.

| Set-up | Transaction log written | Best time |
|---|---|---|
| A: clustered only | 9,021 KB | 91 ms |
| B: + Author index | 11,726 KB (about +30%) | 166 ms |
| C: + Author + Owner indexes | 14,132 KB (about +57%) | 272 ms |

**One line for the exercise:** every extra index logs and stores its own copy of each new row, so three indexes cost about 1.6 times the log volume and about 3 times the insert time of the clustered index alone.

A caveat I hit: after a `ROLLBACK` the pages stay allocated, so the clustered index grew from 4,162 to 11,506 pages. `06-write-cost.sql` ends with `ALTER INDEX ALL ... REBUILD` to return to a clean state. This is also a real-world lesson: tables with many inserts and deletes need index maintenance.

## Backend concept

**A page is the unit of storage and reading.** SQL Server stores data in 8 KB pages and always reads whole pages. A "logical read" is one page touched, so fewer reads means less work. Here about 24 rows fit on a page.

**Clustered index:** the table's rows stored in the order of the key, as a B-tree (root, middle, leaf pages). There can be only one, because rows can be stored in only one order. A seek reads about 3 pages however large the table is. Without one, the table is a heap and a search must scan every page.

**Non-clustered index:** a separate, smaller B-tree with the key and a pointer to the row. If the query needs columns the index lacks, each matching row costs a **Key Lookup** back into the table. `INCLUDE` stores extra columns at the leaf so the index can **cover** a query with no lookups. Covering is per query.

**The trade-off.** Reads get faster, writes get slower, and storage grows. The optimizer decides per query: if a filter matches too many rows, it estimates that scanning is cheaper than many lookups, and it ignores the index.

**Python comparison.** A clustered index is like a list kept sorted by key, searched with binary search (`bisect`). A non-clustered index is like a separate `dict` mapping `author` to a list of row positions: fast to find, but you still fetch each row from the main list. Every `append` must also update every dict, which is the write tax.

## Where it applies in this repo

- `QuotesDbContext` defines only the `Id` primary key. A "quotes by author" or "my newest quotes" endpoint would scan the whole table.
- EF Core's soft-delete filter adds `IsDeleted = 0` to queries but creates no index, so Q3's `IsDeleted` filter costs a Key Lookup per candidate row.
- Adding an index in this project means `HasIndex(...)` in `OnModelCreating` plus a migration, reviewed before it is applied.

## What if I change X

| Change | Effect |
|---|---|
| Drop the clustered index | Q1 goes back to scanning all pages (4,121 reads) |
| Put `Text` in the Author index `INCLUDE` | Q2 is covered (no lookups) but the index grows by roughly the size of the whole text column |
| Reverse the owner key to `(CreatedAtUtc, OwnerId)` | The seek on owner no longer works; the query scans or sorts again |
| Query `WHERE Author = 'Marcus Aurelius'` with the plain Author index | The optimizer scans: 20,000 lookups cost more than the scan |
| Query `WHERE Author LIKE '%42'` | A leading wildcard cannot seek; it scans the index |
| Add many more indexes | Each insert, update and delete does more work and logs more |

## Interview questions

**Clustered versus non-clustered?** The clustered index is the table's data in key order, one per table. A non-clustered index is a separate structure pointing back to the rows, many per table.

**What is a Key Lookup and how do you remove it?** A per-row trip from a non-clustered index back to the clustered index for columns the index lacks. Remove it by adding those columns with `INCLUDE`, or by selecting fewer columns.

**Why did the optimizer ignore the Author index for the hot author?** It matches 20% of the rows; 20,000 lookups cost more than one scan. Covering the query changed the answer.

**What does an index cost?** Storage, extra work on every insert, update and delete, and maintenance. Measured here: three indexes logged about 1.6 times the volume of one.

**How do you read an execution plan?** Check the operator that touches the table (Seek versus Scan), look for Key Lookups and Sorts, and compare logical reads with `SET STATISTICS IO ON`.

## Playbook: a query is slow

1. Capture the actual plan and `SET STATISTICS IO ON` reads; do not guess.
2. Find the expensive operator: a Scan on a large table, a Key Lookup repeated many times, or a Sort.
3. Check that the filter column is the leading key of an index and is not wrapped in a function or a leading wildcard.
4. If lookups dominate, consider `INCLUDE`; if a Sort dominates, match the index order to `ORDER BY`.
5. Before adding the index, count the write cost and whether other queries benefit.
6. Re-measure after the change. Keep only indexes that earn their cost.

## Check your understanding

Answer in your own words, then we review before moving on.

1. Why did a full scan cost 4,146 reads after the clustered index, but 4,121 on the heap?
2. Q2 needs `Text`, so it kept a Key Lookup after `INCLUDE (CreatedAtUtc)`. What are two ways to remove it, and what does each cost?
3. Why did the optimizer ignore the Author index for the hot author until the index covered the query?
4. Why does the owner index have no Sort step for Q3?
5. Which of the three set-ups cost the most to insert into, and why does that make "index every column" a bad idea?

## Limitations

- `CreatedAtUtc` is lab-only; the real `Quotes` table has no date column.
- One local container and one run set: times are indicative, and only reads and log volume are stable.
- Rows are about 320 bytes; real quote text may be longer or shorter, so page counts would differ.
- The 100,000 generated rows are skewed on purpose (one hot author, rare authors, 500 owners); real data may differ.
- Only inserts were measured for write cost, not updates or deletes.
- The `.sqlplan` files are checked as well-formed XML but were not opened in SSMS or Azure Data Studio.
- No indexes were added to the real database.
