# Day 10, piece 42: query translation and projections (EF Core)

Assignment: know what EF Core sends to the database. Log the generated SQL. Take a query that pulls whole
entities and rewrite it with `.Select(x => new Dto { ... })` so the SQL fetches only the needed columns. Catch one
accidental client-side evaluation. Exercise to paste: the original SQL, the projected query and its leaner SQL,
and the client-side evaluation that was caught and fixed.

Status: all 4 phases done (project, seed, SQL logging; whole entities vs projection; accidental client-side
evaluation and the two other client-evaluation behaviours; final summary, quiz, limits). Nothing is pushed or
merged yet.

## The exercise answer in one place

**1. The original SQL EF Core generated** (whole entities with `Include`, 11 columns):
```sql
SELECT [q].[Id], [q].[AuthorId], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[Notes], [q].[OwnerId], [q].[Text], [a].[Id], [a].[Biography], [a].[Country], [a].[Name]
FROM [Quotes] AS [q]
INNER JOIN [Authors] AS [a] ON [q].[AuthorId] = [a].[Id]
WHERE [q].[IsDeleted] = CAST(0 AS bit)
ORDER BY [q].[Id]
```

**2. The projected query and its leaner SQL** (4 columns):
```csharp
context.Quotes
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
```sql
SELECT [q].[Id], [q].[Text], [a].[Name] AS [AuthorName], [q].[CreatedAtUtc]
FROM [Quotes] AS [q]
INNER JOIN [Authors] AS [a] ON [q].[AuthorId] = [a].[Id]
WHERE [q].[IsDeleted] = CAST(0 AS bit)
ORDER BY [q].[Id]
```
Measured on my machine for 10,000 rows (Release build, SQL Server in Docker on the same PC): estimated payload
22.34 MB against 2.95 MB (13%), client allocation 23.61 MB against 6.00 MB, time about 300 to 430 ms against
about 50 to 65 ms (several runs; times vary by machine and run).

**3. The client-side evaluation I caught and fixed:** a source typed `IEnumerable<Quote>` followed by
`.Where(q => q.OwnerId == ownerId)` sent `SELECT ... FROM [Quotes] AS [q]` with no `WHERE`, so EF Core read
10,000 rows to return 198. Typing it `IQueryable<Quote>` gives `... WHERE [q].[OwnerId] = @ownerId` and 198 rows
read: 0.50 MB instead of about 19.6 MB allocated, and about 17 to 21 times faster. I caught it because the log had
no `WHERE` although the C# had a filter, and because rows read (10,000) far exceeded rows returned (198).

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
| 3 | Accident (`IEnumerable<Quote>` then `Where`): SQL has no `WHERE` | `dotnet run -c Release -- clienteval` | passed |
| 3 | Accident: EF Core read all 10,000 rows to return 198 | same command | passed: rows read 10,000, rows returned 198 |
| 3 | Fix (`IQueryable<Quote>`): SQL has `WHERE [q].[OwnerId] = @ownerId` | same command | passed (after fixing my own check, see "Bugs found in my test code") |
| 3 | Fix: EF Core reads only the 198 matching rows | same command | passed |
| 3 | Accident and fix return exactly the same quotes | same command | passed |
| 3 | A `Where` that calls my own C# method throws `could not be translated` | same command | passed |
| 3 | A C# method in the final `Select` runs on the client, the filter stays in SQL | same command | passed (after the same fix) |
| 3 | That `Select` fetches only `[Id]` and `[Text]` | same command | passed |
| 3 | The fix allocates fewer bytes than the accident (median of 10 runs) | same command | passed: 0.50 MB against 19.60 MB |
| 3 | Untranslatable `Where` fixed: `q.Id % 7 == 0` becomes `WHERE [q].[Id] % 7 = 0` | same command | passed (added after you asked me to sort out the other behaviours) |
| 3 | That fix returns the same rows as my C# method | same command | passed: 1,428 ids, expected 1,428 |
| 3 | Trap: passing the whole `Quote` entity to the C# method in `Select` fetches every column including `[Notes]` | same command | passed |
| 3 | Trap: labels identical to the narrow version, only the SQL is wider | same command | passed |
| 3 | Whole `clienteval` command | same command | first run (9 checks): 7 passed, 2 failed (my check, not EF Core); then 3 runs: `9 passed, 0 failed`; after adding the 4 checks above: `13 passed, 0 failed` in 3 runs, exit code 0 each time |
| 4 | Final end-to-end run on a fresh container, Release build, in order: `seed`, `logging`, `projection`, `clienteval` (twice) | the commands in order | `seed` 500 authors and 10,000 quotes, exit 0; `logging` 4 passed; `projection` 12 passed; `clienteval` 13 passed both times; all exit code 0, 0 failed |
| 4 | Final summary, mentor Q&A, playbook, quiz, limits | written in this README | the quiz is for you to answer; none of it is graded or run |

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
| `ProjectionLab/Program.cs` | command line: `seed`, `count`, `logging`, `projection`, `clienteval` |
| `ProjectionLab/QuoteListItemDto.cs` | Phase 2: the four values a quote list screen shows |
| `ProjectionLab/ProjectionDemo.cs` | Phase 2: the same screen written three ways; SQL captured, compared and measured |
| `ProjectionLab/ClientEvaluationDemo.cs` | Phase 3: the accidental client-side evaluation, the fix, what EF Core refuses to do silently |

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

## Phase 3: the client-side evaluation I caught

Client-side evaluation means work that should run in SQL Server runs in C# instead. What EF Core really does
(since EF Core 3.0), which I confirmed with the demo:

- A filter it cannot translate **throws**. It does not filter in memory behind your back.
- A C# method inside the **final** `Select` is allowed and runs in C# on rows already fetched.
- The silent, expensive accident is **leaving the database query by accident**: typing the source as `IEnumerable`
  (or calling `AsEnumerable()` / `ToList()`) before the `Where`.

**The accident** (compiles without a warning, returns the right result):
```csharp
IEnumerable<Quote> allQuotes = context.Quotes;                    // typed as IEnumerable
List<Quote> mine = allQuotes.Where(q => q.OwnerId == ownerId).ToList();
```
`Where` on an `IEnumerable` is `Enumerable.Where` (a C# delegate), not `Queryable.Where` (an expression EF Core can
translate). SQL EF Core sent, copied from the log:
```sql
SELECT [q].[Id], [q].[AuthorId], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[Notes], [q].[OwnerId], [q].[Text]
FROM [Quotes] AS [q]
```
No `WHERE`. EF Core read 10,000 rows (counted as tracked entities) to return 198.

**The fix:** type the source as `IQueryable<Quote>` (or just chain `context.Quotes.Where(...)`):
```csharp
IQueryable<Quote> allQuotes = context.Quotes;
List<Quote> mine = allQuotes.Where(q => q.OwnerId == ownerId).ToList();
```
```sql
SELECT [q].[Id], [q].[AuthorId], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[Notes], [q].[OwnerId], [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[OwnerId] = @ownerId
```
EF Core read 198 rows. Both versions returned exactly the same 198 quotes, so the result alone never shows the bug.

**How I caught it:** two signs, both mechanical. (1) The logged SQL has no `WHERE` although the C# has a filter.
(2) The number of rows EF Core materialized (10,000) is far larger than the number returned (198).

## Phase 3: how to run it

```powershell
cd "Day-10/piece 42/ProjectionLab"
dotnet run -- seed
dotnet run -c Release -- clienteval
```

Expected: the three SQL sections, `PASS` lines and `Summary: 9 passed, 0 failed`. The owner count (198) comes from
the seeded data, so it should match mine after `seed`. Times differ on your machine.

## Phase 3 results (measured, same setup as Phase 2)

| | Accident (filter in C#) | Fix (filter in SQL) |
|---|---|---|
| Rows read from the database | 10,000 | 198 |
| Rows returned | 198 | 198 |
| Allocated (median of 10 runs) | 19.60 to 19.90 MB | 0.50 MB |
| Time (median of 10 runs) | 150 to 179 ms | 8.5 to 9.8 ms |

The ranges are the lowest and highest median over 8 runs of the whole command (5 before and 3 after I added the
sections below). The fix allocated 0.50 MB every time; the accident allocated 19.60 MB in six runs and 19.90 MB in
two, so allocation is stable to within about 2 percent, not identical. The fix was about 17 to 21 times faster on my
machine (database on the same PC; against a
remote database the accident would also send 10,000 rows over the network, which I did not measure).

The other two behaviours, in brief (the next section explains them and shows the fixes):

| Case | What happened |
|---|---|
| `Where(q => IsLuckyNumber(q.Id))`, my own C# method | `InvalidOperationException: The LINQ expression 'DbSet<Quote>() .Where(q => ClientEvaluationDemo.IsLuckyNumber(q.Id))' could not be translated` |
| `Select(q => MakeLabel(q.Id, q.Text))`, my own C# method in the final `Select` | allowed; SQL was `SELECT [q].[Id], [q].[Text] FROM [Quotes] AS [q] WHERE [q].[OwnerId] = @ownerId`; `MakeLabel` ran in C# for the 198 returned rows |

## Phase 3: the other two behaviours, sorted out

### Behaviour 2: a `Where` that calls my own C# method throws

```csharp
private static bool IsLuckyNumber(int id) => id % 7 == 0;

context.Quotes.Where(q => IsLuckyNumber(q.Id)).ToList();   // throws
```
```
InvalidOperationException: The LINQ expression 'DbSet<Quote>() .Where(q => ClientEvaluationDemo.IsLuckyNumber(q.Id))' could not be translated
```
EF Core turns the lambda into SQL by reading its expression tree. It has no way to turn a call to my C# method into
SQL, so it refuses. This is the safe behaviour: the mistake cannot stay silent.

**Fix: write the rule inline with operators EF Core knows.**
```csharp
context.Quotes.Where(q => q.Id % 7 == 0).Select(q => q.Id).ToList();
```
```sql
SELECT [q].[Id] FROM [Quotes] AS [q] WHERE [q].[Id] % 7 = 0
```
It returned 1,428 ids, the same number my C# method selects when run over ids 1 to 10,000 (the program checks both
the count and that every returned id satisfies the C# rule). Options when the rule cannot be written inline:
use `EF.Functions` methods that EF Core does translate (for example `EF.Functions.Like`), move the rule into
a database function or view, or fetch a narrowed result first and only then call `AsEnumerable()` on purpose.

### Behaviour 3: a C# method in the final `Select` runs on the client

```csharp
.Select(q => MakeLabel(q.Id, q.Text))
```
```sql
SELECT [q].[Id], [q].[Text] FROM [Quotes] AS [q] WHERE [q].[OwnerId] = @ownerId
```
This is allowed. EF Core fetched the two columns that go into the call and ran `MakeLabel` in C# for the 198 rows
that came back. The filter still ran in SQL, so it is harmless here.

**The trap: pass the whole entity to the method.**
```csharp
.Select(q => MakeLabelFromEntity(q))      // method takes a Quote
```
```sql
SELECT [q].[Id], [q].[AuthorId], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[Notes], [q].[OwnerId], [q].[Text]
FROM [Quotes] AS [q] WHERE [q].[OwnerId] = @ownerId
```
EF Core cannot see which properties a C# method reads, so it fetched every column, including the wide `[Notes]`.
The labels were identical to the narrow version (the program checks that); only the SQL got wider.
**Fix:** pass the values the method needs (`MakeLabel(q.Id, q.Text)`), not the entity. This is the same lesson as
Phase 2, arriving through a method call.

### Summary of the three client-evaluation cases

| Case | EF Core behaviour | Danger | What to do |
|---|---|---|---|
| Type becomes `IEnumerable` / `AsEnumerable()` / `ToList()` before `Where` | silently runs the rest in C# | high: reads the whole table | keep `IQueryable` until the last step; check the SQL for a `WHERE` |
| Own C# method inside `Where` | throws `could not be translated` | none: it cannot stay silent | write the rule inline or use a translatable `EF.Functions` method |
| Own C# method inside the final `Select` | runs in C# on the fetched rows | low, unless you pass the whole entity | pass only the needed values; check the SELECT list |

## Bugs found in my test code (and fixed before reporting)

The first run of `clienteval` printed `7 passed, 2 failed`. Both failures were my check, not EF Core.

- I had written the owner id as a `static readonly` field, and my check looked for `WHERE [q].[OwnerId] = @...`.
  The log showed `WHERE [q].[OwnerId] = 7`: EF Core pasted the field's value into the SQL as a literal instead of
  sending a parameter. A value captured from a method parameter or local variable is sent as a parameter
  (`@ownerId`), which is how an id from a real HTTP request arrives. I changed the query methods to take
  `int ownerId` as a parameter and the checks then matched.
- The printed exception message showed only its first line (`The LINQ expression 'DbSet<Quote>()`), because the
  message spans several lines. It now prints the part up to `could not be translated` on one line.

## What the Phase 3 code teaches

- **Where the query stops being a query.** An `IQueryable` is a description of SQL. An `IEnumerable` is a sequence
  already in memory. Once the type becomes `IEnumerable`, or `ToList()` / `AsEnumerable()` runs, every later
  `Where`, `Select` or `OrderBy` runs in C#.
- **The accident hides in method signatures.** A helper that returns `IEnumerable<Quote>` from a `DbSet`, or a
  repository method with that return type, gives every caller a silent full-table read.
- **EF Core protects the common case but not this one.** An untranslatable method inside `Where` throws, so it cannot
  stay silent. Changing the type to `IEnumerable` is perfectly legal C#, so nothing warns you.
- **A C# method in the final `Select` is fine when the rows are already filtered and narrow.** Prove it from the SQL
  (`WHERE` present, only the needed columns), as the demo does.
- **Same result, very different cost.** Both versions returned the same 198 quotes. Only the log and the row
  count show the difference, so check the SQL when you review a query.

## What if I change X? (Phase 3)

These rows are expectations from how EF Core works. I did not measure them in this lab; try them yourself.

| Change | Result |
|---|---|
| Use `AsEnumerable()` before `Where` instead of the `IEnumerable` variable | the same accident: no `WHERE`, every row read |
| Call `ToList()` and then `Where` | the same accident, plus the list of all rows is built first |
| Put `OrderBy` or `Take` after `AsEnumerable()` | they also run in C#: the database sorts nothing and `Take(10)` still reads every row |
| Filter on an index column in the accident version | the SQL has no `WHERE`, so no index can help |
| Call my own method in `Where` after `AsEnumerable()` | it compiles and runs, because it is now LINQ to Objects |

## Interview questions (Phase 3)

**Q: What is client-side evaluation in EF Core?**
A: Part of a query running in C# instead of SQL. Since EF Core 3.0 it is allowed only in the final `Select`. An untranslatable filter throws instead of silently running in memory.

**Q: The result is correct but the endpoint is slow. How do you check for accidental client evaluation?**
A: Log the SQL and read it. If the C# has a filter but the SQL has no `WHERE`, or the rows materialized are far more than the rows returned, the query left the database too early. Then look for `IEnumerable` types, `AsEnumerable()` and `ToList()` before the filter.

**Q: Why does `IEnumerable<Quote> q = context.Quotes; q.Where(...)` compile and not run in SQL?**
A: `Where` on `IEnumerable<T>` takes a delegate (`Func`) and filters in memory. `Where` on `IQueryable<T>` takes an expression tree, which EF Core turns into SQL. The static type picks which one the compiler calls.

**Q: When is `AsEnumerable()` correct?**
A: Deliberately, after the database part of the query is finished, to run something SQL cannot do on a small result.

## Python comparison (Phase 3)

Like calling `.all()` on a SQLAlchemy query and then filtering the list with a Python list comprehension, instead
of adding `.filter(...)` before `.all()`. The code works and returns the same rows, but the database sent the
whole table.

## Python comparison

SQLAlchemy has `create_engine(url, echo=True)`, which prints every SQL statement. `LogTo` is the EF Core
equivalent; keep both off in production. `Select(x => new Dto { ... })` corresponds to selecting columns with `select(Quote.id, Quote.text)` instead of
loading the whole ORM object.

## If this happens to you (playbook)

| Symptom | Likely cause | What to do |
|---|---|---|
| Endpoint is slow, result is correct | the query left SQL early, or it fetches columns it does not need | log the SQL. Look for a missing `WHERE`, and a long `SELECT` list with wide columns. |
| C# has a filter but the logged SQL has no `WHERE` | `IEnumerable` variable or return type, `AsEnumerable()` or `ToList()` before the filter | keep the type `IQueryable` until the last step; return `IQueryable` from query helpers or apply the filter inside them. |
| Rows materialized is far larger than rows returned | same as above | count `ChangeTracker.Entries()` (tracking query) or log the SQL, as `clienteval` does. |
| `InvalidOperationException ... could not be translated` | own C# method, or an unsupported expression, inside `Where` / `OrderBy` | rewrite with operators EF Core knows, use `EF.Functions`, or filter in SQL first and call `AsEnumerable()` on a small result on purpose. |
| `SELECT` list contains columns the screen never shows (`[Notes]`, `[Biography]`) | whole entities, `Include`, or an entity passed to a C# method inside `Select` | `Select` into a DTO with only the needed values. |
| `AsNoTracking()` made the `Include` query use more memory | no identity resolution: one object per row for the related entity | project into a DTO, or use `AsNoTrackingWithIdentityResolution()` if you really need entities. |
| Parameter values missing from the log (`'?'`) | default logging hides them | enable `EnableSensitiveDataLogging()` only in development, never in production. |

## Quiz (answer in your own words; answers are not in this file)

1. The C# has `.Where(q => q.OwnerId == 7)` and the log shows no `WHERE`. Name two code patterns that could cause it.
2. Why does the `IEnumerable` version return the correct result, and so hide the bug?
3. `Where(q => IsLuckyNumber(q.Id))` throws, but `Select(q => MakeLabel(q.Id, q.Text))` works. Why the difference?
4. `Select(q => MakeLabelFromEntity(q))` fetched `[Notes]`. Why, and how do you fix it?
5. Why did `AsNoTracking()` plus `Include` allocate more than the tracking version in Phase 2?
6. The projection needed no `Include`. Where did the `JOIN` come from?
7. When is it correct to call `AsEnumerable()`?
8. Why is `EnableSensitiveDataLogging()` development-only?

## Limitations

- Measured on one development PC with SQL Server in Docker on the same machine. There is no network latency, so
  the "send less data" benefit is under-stated and the CPU parts look larger than against a remote server.
- The payload size is an estimate (sum of `DATALENGTH` of the selected columns), not a network capture.
- One schema (two tables, a required relationship), synchronous queries only; `ToListAsync()` was not measured.
- Time is noisy (medians of 10 runs vary by 10 to 30 percent between runs); allocation is steadier but not
  identical between runs (the accident's 19.60 MB was 19.90 MB in some runs).
- The client-evaluation demo covers `IEnumerable` typing, an untranslatable `Where`, and a C# method in the final
  `Select`. I did not test `AsEnumerable()` and `ToList()` before `Where` separately; the "what if" tables list those
  as expectations.
- I checked EF Core 10.0.0 behaviour only. I did not test other versions.
- Seeding drops and recreates the `ProjectionLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- The `System.Security.Cryptography.Pkcs` 9.0.4 vulnerability warnings (see "Known warnings") are still open.

## Cleanup

```powershell
docker rm -f proj-lab
Remove-Item Env:PROJECTIONLAB_CONNECTION
```
