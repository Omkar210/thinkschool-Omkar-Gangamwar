# Day 7: Window functions (piece 35)

**Task:** use `ROW_NUMBER`, `RANK`, `LAG`/`LEAD`, and a running total with `SUM() OVER (ORDER BY ...)` against the real Quotes schema.

## What is in this folder

| File | What it shows |
|---|---|
| [01-schema-and-seed.sql](01-schema-and-seed.sql) | Scratch database shaped like `Quotes`, `Collections`, `CollectionItems`, with deliberate ties |
| [02-ranking.sql](02-ranking.sql) | `ROW_NUMBER`, `RANK`, `DENSE_RANK` |
| [03-lag-lead-running-total.sql](03-lag-lead-running-total.sql) | `LAG`, `LEAD`, running totals and the frame trap |

## How to run it

Requires Docker Desktop. The password is a throwaway for a local container; never reuse it anywhere real.

```powershell
docker run -d --name joins-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14333:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Wait about 20 seconds, then:

```powershell
foreach ($f in "01-schema-and-seed","02-ranking","03-lag-lead-running-total") {
  docker cp "$f.sql" joins-lab:/tmp/$f.sql
  docker exec joins-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -i /tmp/$f.sql
}
```

Clean up with `docker rm -f joins-lab`. In Git Bash, set `MSYS_NO_PATHCONV=1` first or the `/opt/...` path is rewritten to a Windows path.

## Why these tables

`Quotes` has no timestamp, so `LAG` and a running total have nothing to order by. `CollectionItems.AddedAt` is the only real time column in the schema (it records when a quote was added to a collection), so the time-based queries use it. The seed has ties on purpose: Marcus and Seneca both have 3 visible quotes, and two pairs of items share the exact same `AddedAt`.

## Results

**Ranking authors by visible quote count** (`02-ranking.sql`, query 2):

| Author | Count | ROW_NUMBER | RANK | DENSE_RANK |
|---|---|---|---|---|
| Marcus Aurelius | 3 | 1 | 1 | 1 |
| Seneca | 3 | 2 | 1 | 1 |
| Lao Tzu | 2 | 3 | 3 | 2 |
| Ada Lovelace | 1 | 4 | 4 | 3 |

Keeping zero-quote authors with a `LEFT JOIN` adds Epictetus with count 0, `RANK` 5, `DENSE_RANK` 4.

**Running total of collection 1** (`03-lag-lead-running-total.sql`, query 2). Quotes 1 and 2 were added at the same instant:

| Quote | AddedAt | Default frame | `ROWS` frame |
|---|---|---|---|
| 1 | 12-01 09:00 | 2 | 1 |
| 2 | 12-01 09:00 | 2 | 2 |
| 5 | 12-03 10:30 | 3 | 3 |

**Gaps between adds** with `LAG` (collection 1): `NULL`, 0, 49, 94 and 10 hours.

## Backend concept

**A window function computes over a set of related rows without collapsing them.** `GROUP BY` turns many rows into one. A window function keeps every row and adds a column calculated from its "window". Three parts define the window:

- `PARTITION BY`: which rows belong together (like `GROUP BY`, but rows are kept). Leave it out and the whole result is one partition.
- `ORDER BY`: the order inside the partition. `ROW_NUMBER`, `RANK`, `LAG` and running totals need it.
- The frame (`ROWS` or `RANGE ...`): which neighbouring rows the calculation looks at. It only matters for aggregates like `SUM`.

**Evaluation order.** `FROM`, `WHERE`, `GROUP BY`, `HAVING`, then `SELECT` (window functions are computed here), then `ORDER BY`. Two consequences: you cannot filter on a window function in the same `SELECT`'s `WHERE` (use a CTE), and window functions can use `GROUP BY` results, which is why `RANK() OVER (ORDER BY COUNT(*) DESC)` works.

**Ranking functions on ties:** `ROW_NUMBER` never ties (1,2,3,4), `RANK` ties and then skips (1,1,3,4), `DENSE_RANK` ties and does not skip (1,1,2,3).

**The default frame trap.** With `ORDER BY` and no frame, SQL Server uses `RANGE BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW`. `RANGE` groups rows with equal sort values, so tied rows get the same total. `ROWS` counts physical rows. For running totals, write `ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW` and add a unique tie-breaker to the `ORDER BY`. `RANGE` is also commonly reported as slower on large tables; not measured here.

**Python comparison**
- `ROW_NUMBER() OVER (PARTITION BY a ORDER BY b)` is `df.sort_values("b").groupby("a").cumcount() + 1`.
- `RANK` and `DENSE_RANK` are `groupby("a").b.rank(method="min")` and `method="dense"`.
- `LAG(x)` is `groupby("a").x.shift(1)`; `LEAD` is `shift(-1)`.
- A running total is `groupby("a").x.cumsum()`, which behaves like the `ROWS` frame.

## Where it applies in this repo

- Piece 34's "latest quote per author" is `ROW_NUMBER` with `rn = 1`.
- `CollectionItems.AddedAt` is the kind of column used for activity feeds, "time since last event" and growth charts.
- Any "top N per group" endpoint (top 3 quotes per author, latest login per user).

## What if I change X

| Change | Effect |
|---|---|
| `ROW_NUMBER` without a unique tie-breaker | Which tied row gets 1 is arbitrary and can change between runs |
| `RANK` for "latest per author" | Ties return several rows per author |
| Running total with only `ORDER BY AddedAt` | Tied rows both show the post-group total (2, 2 instead of 1, 2) |
| `COUNT(*)` instead of `COUNT(q.Id)` after a `LEFT JOIN` | A zero-quote author counts as 1 |
| Filter on `RANK` in the same `SELECT`'s `WHERE` | Error: window functions are not allowed in `WHERE` |
| `DATEDIFF(HOUR, ...)` for elapsed time | Counts hour boundaries crossed, not elapsed hours: 93 h 45 min comes back as 94 |
| `LAG` on the first row | `NULL`, not an error; handle it with `COALESCE` or the default argument |

## Interview questions

**ROW_NUMBER vs RANK vs DENSE_RANK?**
`ROW_NUMBER` gives unique numbers, so ties are broken arbitrarily unless you add a tie-breaker. `RANK` gives ties the same number and skips the next ones (1,1,3). `DENSE_RANK` gives ties the same number without skipping (1,1,2). Use `ROW_NUMBER` for "exactly one row per group" and `DENSE_RANK` for "top 3 levels".

**Why can't I use a window function in WHERE?**
`WHERE` runs before `SELECT`, and window functions are computed during `SELECT`. Compute the value in a CTE or subquery and filter in the outer query.

**PARTITION BY versus GROUP BY?**
`GROUP BY` collapses each group to one row. `PARTITION BY` keeps every row and adds a per-group calculation, so you can show a row's details next to its group's count or rank.

**Why does my running total show the same number on two rows?**
The default frame is `RANGE`, which treats rows with equal `ORDER BY` values as one group. Use `ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW` and a unique tie-breaker.

**LAG or a self join to compare a row with the previous one?**
`LAG` is shorter, reads the table once, and handles the first row as `NULL`. A self join needs a way to find "the previous row", which usually means a correlated subquery, the slow shape from piece 34.

## Playbook: a window-function query returns wrong or unstable results

1. Check the `ORDER BY` inside `OVER`. Is it unique? If not, add `Id` and see whether the output changes.
2. For an aggregate window (`SUM`, `AVG`), write the frame explicitly instead of relying on the default.
3. If you need to filter on the result, move the window function into a CTE.
4. Check where the soft-delete filter runs: in `WHERE`, so before the window, or you will rank deleted rows.
5. Check `NULL` handling for `LAG`/`LEAD` at partition edges.
6. Test with ties and with one-row partitions; those are the cases that break.

## Check your understanding

Answer in your own words, then we review before moving on.

1. Why does `RANK()` return 1, 1, 3 for the three authors with counts 3, 3, 2, and what would `DENSE_RANK()` return?
2. Why do quotes 1 and 2 both show running total 2 with the default frame, and what two changes make it 1 then 2 reliably?
3. What does `LAG(AddedAt)` return for the first item in each collection, and does it error?
4. In `RANK() OVER (ORDER BY COUNT(*) DESC)`, why is `COUNT(*)` allowed inside `OVER`?
5. A teammate says "I'll use `DATEDIFF(HOUR, ...)` to bill by elapsed hours." What goes wrong?

## Limitations

- Small seed data only; no performance measurement of window functions (including `RANGE` versus `ROWS`).
- Running totals are per collection and count items (`SUM(1)`), because the schema has no numeric measure to total.
- `LAG`/`LEAD` use `AddedAt`, which records when a quote joined a collection, not when it was written.
- No C# or API code changed in this piece.
