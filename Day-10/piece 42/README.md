# Day 10, piece 42: query translation and projections (EF Core)

Assignment: know what EF Core sends to the database. Log the generated SQL. Take a query that pulls whole
entities and rewrite it with `.Select(x => new Dto { ... })` so the SQL fetches only the needed columns. Catch one
accidental client-side evaluation. Exercise to paste: the original SQL, the projected query and its leaner SQL,
and the client-side evaluation that was caught and fixed.

Status: Phase 1 of 4 done (project, seed, SQL logging). Phases 2 to 4 are listed below as not run yet.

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
| 2 | Whole-entity query vs projection, SQL compared | | not run |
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
| `ProjectionLab/Program.cs` | command line: `seed`, `count`, `logging` (more commands in later phases) |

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

## Python comparison

SQLAlchemy has `create_engine(url, echo=True)`, which prints every SQL statement. `LogTo` is the EF Core
equivalent; keep both off in production. `Select(x => new Dto { ... })` corresponds to selecting columns with `select(Quote.id, Quote.text)` instead of
loading the whole ORM object.

## Limitations (so far)

- Seeding drops and recreates the `ProjectionLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- Numbers and SQL comparisons for Phases 2 to 4 do not exist yet.
