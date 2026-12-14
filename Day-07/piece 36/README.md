# Day 7: set operations from a spec (piece 36)

**Task:** translate three business questions into SQL using `UNION`, `INTERSECT` and `EXCEPT` where they fit: authors with quotes but no tags; authors in both the 'classic' and 'modern' sets; the combined distinct tag list across two categories.

## Files

| File | What it shows |
|---|---|
| [01-schema-and-seed.sql](01-schema-and-seed.sql) | Scratch `SetLab` database, with seed data built around traps |
| [02-set-operations.sql](02-set-operations.sql) | The three queries |
| [03-alternatives-and-differences.sql](03-alternatives-and-differences.sql) | Equivalent forms, `UNION ALL`, the `NULL` and column-order traps |

## Important assumption: what is real and what is lab-only

- **Real tables** (same shape as `QuotesDbContext.cs`): `Quotes`, `Collections`, `CollectionItems`. The 'classic' and 'modern' sets are two collections with those names.
- **Lab-only tables:** `Tags` and `QuoteTags`. The real database has no tags or categories. Making them real would need entity classes, an EF Core migration, endpoints and tests, so this exercise uses a throwaway database instead.
- Raw SQL does not get EF Core's soft-delete query filter, so every query filters `IsDeleted = 0` by hand.

## How to run it

Requires Docker Desktop. The password is a throwaway for a local container; never reuse it anywhere real.

```powershell
docker run -d --name joins-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14333:1433 mcr.microsoft.com/mssql/server:2022-latest
```

After about 20 seconds:

```powershell
foreach ($f in "01-schema-and-seed","02-set-operations","03-alternatives-and-differences") {
  docker cp "$f.sql" joins-lab:/tmp/$f.sql
  docker exec joins-lab /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Lab!Passw0rd#7" -b -W -i /tmp/$f.sql
}
```

Clean up with `docker rm -f joins-lab`. In Git Bash set `MSYS_NO_PATHCONV=1` first.

## The three queries, operators and results

The method: name the two sets, then ask what relationship the question states.

### Q1. Authors with quotes but no tags: `EXCEPT`

```sql
SELECT q.Author FROM dbo.Quotes AS q WHERE q.IsDeleted = 0
EXCEPT
SELECT q.Author FROM dbo.Quotes AS q
INNER JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id
WHERE q.IsDeleted = 0
ORDER BY Author;
```

Result: **Ada Lovelace, Plato**.
Why `EXCEPT`: "has quotes but no tags" is set A (authors with a visible quote) minus set B (authors with a visible tagged quote). It is an author-level question, so Marcus and Maya, who each have one tagged and one untagged quote, are correctly not in the answer.

### Q2. Authors in both 'classic' and 'modern': `INTERSECT`

```sql
SELECT q.Author FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId
WHERE c.Name = N'classic' AND q.IsDeleted = 0
INTERSECT
SELECT q.Author FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes AS q ON q.Id = ci.QuoteId
WHERE c.Name = N'modern' AND q.IsDeleted = 0
ORDER BY Author;
```

Result: **Lao Tzu, Seneca**.
Why `INTERSECT`: "in both" is set A (authors in 'classic') and set B (authors in 'modern'). An author with two quotes in one collection still counts once.

### Q3. Combined distinct tag list across two categories: `UNION`

```sql
SELECT t.Name FROM dbo.Tags AS t WHERE t.Category = N'philosophy'
UNION
SELECT t.Name FROM dbo.Tags AS t WHERE t.Category = N'self-help'
ORDER BY Name;
```

Result: **courage, habits, resilience, stoicism, wisdom** (5 rows).
Why `UNION`: "combined" means A or B, and "distinct" means each name once. `resilience` exists in both categories and appears once. `UNION ALL` would return 6 rows with `resilience` twice.

### Seed traps and what they prove

- **Epictetus** has only a deleted quote, and that quote is tagged and in both collections. The `IsDeleted = 0` filter keeps him out of every result.
- **Marcus and Maya** are partly tagged, which tests the author-level reading of "no tags".
- **`science`** is a third tag category that Q3 must not include. **`habits`** has no quotes but still belongs in the tag list.

## Differences worth knowing (`03-alternatives-and-differences.sql`)

| Topic | What happens |
|---|---|
| `NOT EXISTS` for Q1 | Same rows as `EXCEPT` (verified with two `EXCEPT`s, both 0). Needs `DISTINCT` |
| `GROUP BY ... HAVING COUNT(DISTINCT c.Name) = 2` for Q2 | Same rows as `INTERSECT`. Without `DISTINCT`, two 'classic' quotes would count as "both" |
| `UNION ALL` for Q3 | 6 rows; cheaper because it skips duplicate removal |
| `NULL` in set A {1,2,3} minus set B {2, NULL} | `EXCEPT` and `NOT EXISTS` return 1, 3. `NOT IN` returns **no rows** |
| `NULL` against `NULL` inside a set operator | Treated as equal, so `NULL EXCEPT NULL` leaves 0 rows |
| Column order | Matched by position, not name. Swapping columns raised `Conversion failed when converting the varchar value 'a' to data type int.` |

## Backend concept

**Set operators combine the rows of whole queries.** `UNION` gives rows in either result, `INTERSECT` rows in both, `EXCEPT` rows in the first but not the second. They compare entire rows, which is why both queries need the same number of columns in the same order with compatible types. The result has no duplicates unless you write `UNION ALL`. They treat two `NULL`s as equal, unlike `=`, which makes them safer than `NOT IN` when `NULL`s can appear.

**A join and a set operator answer different questions.** A join adds columns from related rows. A set operator compares two lists. If the question reads like "who is in this list and that list", a set operator states it directly.

**Python comparison.** With `set` objects: `a - b` is `EXCEPT`, `a & b` is `INTERSECT`, `a | b` is `UNION`. A Python `list` concatenation (`a + b`) is `UNION ALL`.

## Where it applies in this repo

- 'classic' and 'modern' map onto `Collections`, so "authors in both" is a real reporting question on `CollectionItems`.
- The soft-delete rule from `Quote.Delete()` and `HasQueryFilter` means any raw SQL report must repeat `IsDeleted = 0`.
- Tagging does not exist yet; if it becomes a feature it needs its own piece with a migration.

## What if I change X

| Change | Effect |
|---|---|
| Remove `IsDeleted = 0` from the first query of Q1 only | Epictetus enters set A through his deleted quote but not set B, so he wrongly appears in the answer. The filter must be on both sides |
| Remove `IsDeleted = 0` from Q2 | Epictetus appears in the answer through the deleted quote that sits in both collections |
| Use `UNION ALL` in Q3 | `resilience` appears twice |
| Write Q1 on tagged quotes instead of authors | Marcus and Maya are wrongly reported |
| Use `NOT IN` against a subquery that can return `NULL` | No rows at all |
| Reorder columns in one side of a set operator | Wrong comparison, or a conversion error |

## Interview questions

**`UNION` versus `UNION ALL`?** `UNION` removes duplicates, which needs a sort or hash step. `UNION ALL` keeps them and is cheaper. Use `UNION ALL` when duplicates are impossible or wanted.

**How do you translate "A but not B"?** Name the two sets, then choose `EXCEPT`, or `NOT EXISTS` when the match is more than whole-row equality. Avoid `NOT IN` against a subquery that can contain `NULL`.

**Why can `NOT IN` return nothing?** `x NOT IN (2, NULL)` means `x <> 2 AND x <> NULL`. Comparing with `NULL` is unknown, so every row is rejected.

**What do `INTERSECT` and `EXCEPT` do with `NULL`s?** They treat two `NULL`s as equal, unlike `=`.

**Why does the order of columns matter?** Columns are matched by position. A mismatch causes a conversion error or, with compatible types, a silently wrong comparison.

## Playbook: a set-operation result looks wrong

1. Check both queries return the same columns in the same order, with the same types.
2. Check the soft-delete filter on **both** sides.
3. Check whether the question is about the author, the quote, or the tag: that decides what is in each set.
4. Look for `NULL`s: a `NOT IN` returning nothing is the first suspect.
5. Check whether you need `UNION` or `UNION ALL`.
6. Compare two equivalent forms with `EXCEPT` both ways; both should be empty.

## Check your understanding

Answer in your own words, then we review before moving on.

1. Why is Marcus not in the answer to Q1, even though one of his quotes has no tag?
2. Why would Epictetus appear in Q2 if the `IsDeleted = 0` filter were removed?
3. What does Q3 return with `UNION ALL`, and when is that the right choice?
4. Why does `x NOT IN (SELECT y ...)` return no rows when `y` contains a `NULL`, while `EXCEPT` does not?
5. What goes wrong if two queries in an `INTERSECT` list their columns in a different order?

## Limitations

- `Tags` and `QuoteTags` are lab-only; the real database has no tags or categories.
- 'classic' and 'modern' are collections named by me, not data from your database.
- Seed data is tiny; no performance measurement of set operators against joins.
- Author is free text, so spelling variants count as different authors.
- No C# changed.
