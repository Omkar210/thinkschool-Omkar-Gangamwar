# Day 10, piece 42: query translation and projections (EF Core)

Assignment: know what EF Core sends to the database. Log the generated SQL. Take a query that pulls whole
entities and rewrite it with `.Select(x => new Dto { ... })` so the SQL fetches only the needed columns. Catch one
accidental client-side evaluation. Exercise to paste: the original SQL, the projected query and its leaner SQL,
and the client-side evaluation that was caught and fixed.

Status: Phases 1 and 2 of 4 done (project, seed, SQL logging; whole entities vs projection). Phases 3 and 4 are
listed below as not run yet.

## Test and result log

Every phase adds its tests and their real results here. "Passed" means the program printed PASS for that claim in
the run named in the row. Nothing in this table is an expectation.

| Phase | What was checked | How | Result |
|---|---|---|---|
| 1 | Project builds | `dotnet build` | passed: 0 errors; the only warnings are NU1902 and NU1903 (see "Known warnings") |
| 1 | Seed creates the data | `dotnet run -- seed` | passed: `Authors rows = 500, Quotes rows = 10000` |
| 1 | Row counts after seeding | `dotnet run -- count` | passed: `Authors rows = 500, Quotes rows = 10000` |
| 1 | Data shape (SQL query on the container) | `sqlcmd` | passed: 10,000 quotes, 500 distinct authors, `AuthorId` 1..500, 0 quotes without an author, average `Text` 277 bytes, average `Notes` 800 bytes, average author `Biography` 1,200 bytes |
| 1 | EF Core logs one SQL command per query | `dotnet run -- logging` | passed: 1 command logged in each of 2 runs |
| 1 | SQL text is the same with and without sensitive logging | same command | passed |
| 1 | Default logging hides parameter values | same command | passed: parameters shown as `'?'` |
| 1 | `EnableSensitiveDataLogging` shows parameter values | same command | passed: `@ownerId='7'` visible |
| 1 | Whole `logging` command | same command | `Summary: 4 passed, 0 failed`, exit code 0; run twice |
| 2 | Each of the 3 variants sends exactly one SQL command | `dotnet run -c Release -- projection` | passed |
| 2 | A (tracking) and B (`AsNoTracking`) send identical SQL | same command | passed |
| 2 | A selects 11 columns of two tables, including `[Notes]` and `[Biography]` | same command | passed |
| 2 | C (projection) selects 4 columns and none of `[Notes]`, `[Biography]`, `[IsDeleted]` | same command | passed |
| 2 | C still has the `JOIN [Authors]` although the query has no `Include` | same command | passed |
| 2 | WHERE and ORDER BY are the same in A and C | same command | passed |
| 2 | All three variants return 10,000 rows with equal `Id`, `Text`, `AuthorName`, `CreatedAtUtc` | same command | passed |
| 2 | Estimated payload (DATALENGTH of selected columns, 10,000 rows) | same command | passed: 22.34 MB whole entities, 2.95 MB projection (13%) |
| 2 | Tracking shares 1 `Author` object per author, `AsNoTracking` makes 1 per row | same command | passed: 500 against 10,000 distinct objects |
| 2 | Projection allocates fewer bytes than both whole-entity variants (median of 10 runs) | same command | passed: 6.00 MB against 23.61 MB and 31.23 MB |
| 2 | Whole `projection` command | same command | first run: 11 passed, 0 failed (before I added the Author-object check); then 3 runs in a row: `Summary: 12 passed, 0 failed`, exit code 0 each time |
| 3 | Client-side evaluation caught and fixed | | not run |
| 4 | Final end-to-end run | | not run |

## Known warnings

`dotnet build` prints NU1902 and NU1903 for `System.Security.Cryptography.Pkcs` 9.0.4. It comes in through
`Microsoft.EntityFrameworkCore.SqlServer` 10.0.0, the same version the existing `QuotesApi` uses. I did not
override it in this lab. Before shipping the API, check for a patched EF Core package.

## Files

| File | Purpose |
|---|---|
| `ProjectionLab/ProjectionLab.csproj` | console app, `net10.0`, one package: `Microsoft.EntityFrameworkCore.SqlServer` 10.0.0 |
| `ProjectionLab/Author.cs` | `Author` entity; `Biography` is a wide column on purpose |
| `ProjectionLab/Quote.cs` | `Quote` entity with an `Author` navigation property; `Notes` is a wide column on purpose |
| `ProjectionLab/LabDbContext.cs` | tables, column lengths, the foreign key from `Quote` to `Author` |
| `ProjectionLab/LabDatabase.cs` | creates contexts (optionally with SQL logging) and seeds 500 authors and 10,000 quotes |
| `ProjectionLab/SqlCapture.cs` | records the SQL EF Core executes; separates the SQL text from the duration and parameter line |
| `ProjectionLab/Checks.cs` | pass/fail recorder; the program exits with code 1 if any check fails |
| `ProjectionLab/Program.cs` | command line: `seed`, `count`, `logging`, `projection` (more commands in later phases) |
| `ProjectionLab/QuoteListItemDto.cs` | Phase 2: the four values a quote list screen shows |
| `ProjectionLab/ProjectionDemo.cs` | Phase 2: the same screen written three ways; SQL captured, compared and measured |

## How to run Phase 1

Use a throwaway SQL Server in Docker. The password is only for this local container.

```powershell
docker run -d --name proj-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14340:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Wait about 20 seconds for SQL Server to start, then in the same PowerShell window:

```powershell
$env:PROJECTIONLAB_CONNECTION = "Server=localhost,14340;Database=ProjectionLab;User Id=sa;Password=Lab!Passw0rd#7;TrustServerCertificate=True;Encrypt=True"
cd "Day-10/piece 42/ProjectionLab"
dotnet run -- seed
dotnet run -- count
dotnet run -- logging
```

Expected: `Seeded. Authors rows = 500, Quotes rows = 10000`, the same counts for `count`, and for `logging` four
`PASS` lines and `Summary: 4 passed, 0 failed`. Seeding takes about 10 seconds. `seed` drops and recreates the
`ProjectionLab` database, so use it only on a throwaway server.

Common errors:
- `Set the PROJECTIONLAB_CONNECTION environment variable`: you set it in a different PowerShell window.
- `A network-related or instance-specific error`: the container is not ready yet; wait and retry.
- `Cannot open database "ProjectionLab"` on `count` before `seed`: run `seed` first.

Cleanup: `docker rm -f proj-lab`.

## What the Phase 1 code teaches

- **Log the SQL you send.** `LogTo(sink, new[] { RelationalEventId.CommandExecuted }, LogLevel.Information)` gives
  one message per SQL command. A message has three kinds of lines: a log header, an `Executed DbCommand (36ms)
  [Parameters=...]` line (the duration changes every run), and the SQL itself. `SqlCapture.SqlOnly` keeps only the
  SQL, so two runs can be compared exactly. I made this mistake in piece 41 (compared the duration line too) and
  built the separation in from the start here.
- **Parameters are hidden by default.** The default log shows `@ownerId='?'`. `EnableSensitiveDataLogging()` shows
  `@ownerId='7'`. Those values can be personal data, so use it in development only and never in production logs.
- **A variable becomes a parameter.** `Where(q => q.OwnerId == ownerId)` sends `@ownerId`, not the number, which
  is what protects you from SQL injection. The demo uses a variable on purpose, so a parameter appears in the log.
- **Wide columns make the lesson visible.** `Quote.Notes` (800 bytes per row) and `Author.Biography` (1,200 bytes per
  row) are columns a list screen never shows. Phase 2 shows the original query fetching them for every row.

## Phase 2: the three queries

The screen: "list all active quotes with the author name". It needs four values per row: quote id, text, author
name, creation time.

```csharp
// A. The original: whole entities with Include (tracking is the default), then copy four values out in C#.
List<Quote> quotes = context.Quotes
    .Include(q => q.Author)
    .Where(q => !q.IsDeleted)
    .OrderBy(q => q.Id)
    .ToList();
// ...then a foreach that builds a QuoteListItemDto from each quote.

// B. Same as A with .AsNoTracking() before Include. Added only to separate "tracking" from "too many columns".

// C. The rewrite: the Select is part of the query, so EF Core translates it to SQL.
List<QuoteListItemDto> items = context.Quotes
    .Where(q => !q.IsDeleted)
    .OrderBy(q => q.Id)
    .Select(q => new QuoteListItemDto
    {
        Id = q.Id,
        Text = q.Text,
        AuthorName = q.Author.Name,
        CreatedAtUtc = q.CreatedAtUtc
    })
    .ToList();
```

## Phase 2: the SQL EF Core generated (captured from the log, copied from the program output)

Original (A, and identical for B), 11 columns:
```sql
SELECT [q].[Id], [q].[AuthorId], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[Notes], [q].[OwnerId], [q].[Text], [a].[Id], [a].[Biography], [a].[Country], [a].[Name]
FROM [Quotes] AS [q]
INNER JOIN [Authors] AS [a] ON [q].[AuthorId] = [a].[Id]
WHERE [q].[IsDeleted] = CAST(0 AS bit)
ORDER BY [q].[Id]
```

Projection (C), 4 columns:
```sql
SELECT [q].[Id], [q].[Text], [a].[Name] AS [AuthorName], [q].[CreatedAtUtc]
FROM [Quotes] AS [q]
INNER JOIN [Authors] AS [a] ON [q].[AuthorId] = [a].[Id]
WHERE [q].[IsDeleted] = CAST(0 AS bit)
ORDER BY [q].[Id]
```
(The program prints each statement on one line; I added line breaks here for reading.)

## Phase 2: how to run it

With the container from Phase 1 running and the environment variable set in the same PowerShell window:

```powershell
cd "Day-10/piece 42/ProjectionLab"
dotnet run -- seed
dotnet run -c Release -- projection
```

Run `seed` once first so the data is fresh. Use `-c Release` for the cost table. Expected: the three SQL
statements above, `PASS` lines and `Summary: 12 passed, 0 failed`. The time column differs on your machine.

## Phase 2 results (measured, SQL Server 2022 in Docker on the same PC, .NET 10.0.404, EF Core 10.0.0, Release)

| | A. whole entities, tracking | B. whole entities, `AsNoTracking` | C. projection |
|---|---|---|---|
| Columns selected | 11 | 11 | 4 |
| Estimated payload for 10,000 rows (`DATALENGTH` of the selected columns) | 22.34 MB | 22.34 MB | 2.95 MB (13%) |
| Allocated by the client for 10,000 rows (median of 10) | 23.61 MB | 31.23 MB | 6.00 MB |
| Time for 10,000 rows (median of 10) | 311 to 396 ms | 297 to 358 ms | 51 to 66 ms |
| Distinct `Author` objects created | 500 | 10,000 | not applicable (no entities) |

The time ranges are the lowest and highest median over 4 runs of the whole command. Allocation figures were
identical in every run. The projection took about one sixth of the time of the whole-entity versions. The time
includes the database work, sending the rows to the program and building the objects; I did not measure those
parts separately, so I do not claim which of them is the biggest.

Payload is an estimate: the sum of `DATALENGTH` of the selected columns over all rows. It ignores protocol
overhead and is not a network capture. The author columns are counted once per quote row because the join repeats
them, which is why the whole-entity payload is large: 10,000 rows times 1,200 bytes of `Biography` alone is
about 11.4 MB.

## What the Phase 2 code teaches

- **`Include` loads whole entities.** `Include(q => q.Author)` asks for every column of `Quote` and `Author`, even
  when the screen shows four values. The wide `Notes` and `Biography` columns were sent for every row.
- **`Select` into a DTO changes the SQL, not just the C# result.** EF Core translates the projection, so the
  `SELECT` list shrinks from 11 columns to 4. Mapping to a DTO in C# after `ToList()` (variants A and B) is too late:
  the columns were already fetched.
- **You do not need `Include` when you project.** Reading `q.Author.Name` inside the `Select` made EF Core add the
  `JOIN` itself. `Include` is for loading related entities you will use as entities.
- **`AsNoTracking` alone is not the fix.** A and B send identical SQL. B was not cheaper: it allocated more than A
  (31.23 MB against 23.61 MB). I counted why: tracking does identity resolution, so the 10,000 quotes share 500
  `Author` objects; plain `AsNoTracking` has none, so each row got its own `Author` object with its own
  `Biography` string (10,000 distinct objects). This is the cost of "no identity resolution" that piece 41
  described, now visible on a query with `Include`.
- **A projection is also not tracked.** C returns plain DTOs, so there is no tracker and no per-entity snapshot.
  Do not use a projection when you intend to edit and save the entity.
- **Check the SQL, not only the result.** All three variants returned the same 10,000 values. Only the logged SQL
  shows the difference.

## What if I change X? (Phase 2)

These rows are expectations from how EF Core works. I did not measure them in this lab; try them yourself.

| Change | Result |
|---|---|
| Select the whole `Quote` but only `q.Author.Name` for the author | fewer author columns, still all 7 quote columns including `[Notes]` |
| Add `.AsSplitQuery()` to A | for a single reference navigation it should make no difference; split queries matter for collection `Include` |
| Make the foreign key optional (`int? AuthorId`) | the join would be a `LEFT JOIN` and rows without an author would appear with a null name |
| Project to an anonymous type instead of a DTO | the same four-column SQL; a DTO is better when the result leaves the method |
| Call a C# method inside the `Select` (for example `FormatName(q.Author.Name)`) | the method runs in C# on the rows already fetched; this is what Phase 3 looks at |

## Interview questions (Phase 2)

**Q: How do you know what SQL EF Core sends?**
A: Log it. `LogTo(..., RelationalEventId.CommandExecuted)` in development, or `ToQueryString()` on a query. Parameter values stay hidden unless `EnableSensitiveDataLogging()` is on, which belongs to development only.

**Q: Why use `Select` into a DTO instead of returning entities?**
A: The SQL asks only for the needed columns, so less data is sent and fewer objects are built, nothing is tracked, and the API does not accidentally expose entity columns. In my test the payload was 13% of the whole-entity payload and the query took about a sixth of the time.

**Q: Is `AsNoTracking()` enough to make a list query cheap?**
A: No. It changes only client-side tracking. The SQL still returns every column. In my test it allocated more than the tracking version because it also loses identity resolution.

**Q: When would you still load whole entities?**
A: When you will modify and save them, or when the code really uses most of the columns.

## Python comparison (Phase 2)

Same as loading full ORM objects in SQLAlchemy (`session.query(Quote).options(joinedload(Quote.author))`) versus
selecting only the columns you need (`session.query(Quote.id, Quote.text, Author.name)`). Pydantic or a plain
dataclass plays the role of the DTO.

## Python comparison

SQLAlchemy has `create_engine(url, echo=True)`, which prints every SQL statement. `LogTo` is the EF Core
equivalent; keep both off in production. `Select(x => new Dto { ... })` corresponds to selecting columns with `select(Quote.id, Quote.text)` instead of
loading the whole ORM object.

## Limitations (so far)

- Seeding drops and recreates the `ProjectionLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- Numbers and SQL comparisons for Phases 2 to 4 do not exist yet.
