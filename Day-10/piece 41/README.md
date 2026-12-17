# Day 10, piece 41: EF Core change tracker and `AsNoTracking()`

Assignment: show identity resolution, when entities are tracked and not tracked, and the read-path win of
`AsNoTracking()`. Measure time and allocations on a 10,000-row read with and without tracking.

Status: Phases 1 and 2 of 4 done (project and seed; identity resolution and tracked vs not tracked).
Phases 3 and 4 are listed below as not run yet.

## Test and result log

This table is updated at the end of every phase. A row says what was run, the actual result, and whether it
passed. "Not run" means it has not been run, not that it passed.

| Phase | What was checked | How | Result |
|---|---|---|---|
| 1 | Project builds | `dotnet build` | passed: 0 errors, 4 warnings (see "Known warnings") |
| 1 | Seed inserts exactly 10,000 rows | `dotnet run -- seed` (exit code 0) | passed: `Seeded. Quotes rows = 10000` |
| 1 | Seed data shape | SQL: `COUNT`, `COUNT(DISTINCT Author)`, `MIN/MAX(Id)`, `AVG(DATALENGTH(Text))` | 10,000 rows, 500 authors, Id 1 to 10000, Text about 277 bytes |
| 2 | Identity resolution (4 scenarios, 6 checks) | `dotnet run -- tracking` | passed: 6 of 6 |
| 2 | Tracked vs not tracked, states, `SaveChanges` behaviour (5 scenarios, 11 checks) | `dotnet run -- tracking` | passed: 11 of 11 |
| 2 | Whole `tracking` command, run twice in a row | `dotnet run -- tracking` | `Summary: 17 passed, 0 failed` both times, exit code 0 |
| 2 | Demos leave the data unchanged | SQL after the runs: rows with `Text LIKE 'Edited%'` | 0 of 10,000 (every edit ran in a rolled-back transaction) |
| 3 | 10k read: time, allocations, Gen0 GCs, three variants | not run | |
| 4 | Final summary and quiz | not run | |

## Known warnings

`dotnet build` reports NU1902 and NU1903: the transitive package `System.Security.Cryptography.Pkcs` 9.0.4
has known vulnerabilities (reported by NuGet). It comes in through `Microsoft.EntityFrameworkCore.SqlServer`
10.0.0 (via the SQL Server client library), not from code in this lab, and the Quotes API in
`Day-05/piece 33` references the same EF Core package. This lab is a local console program that talks only to
a throwaway container on localhost and processes no untrusted input. I did not add a package override, because
the lab should use the same package versions as the API. Before shipping the real API, check for a patched
`Microsoft.EntityFrameworkCore.SqlServer` and update it as a separate change.

## Files

| File | Purpose |
|---|---|
| `TrackingLab/TrackingLab.csproj` | console app, `net10.0`, one package: `Microsoft.EntityFrameworkCore.SqlServer` 10.0.0 |
| `TrackingLab/Quote.cs` | the entity: Id, Text, Author, OwnerId, CreatedAtUtc, IsDeleted |
| `TrackingLab/LabDbContext.cs` | the DbContext (it owns the change tracker) |
| `TrackingLab/LabDatabase.cs` | creates contexts from an environment variable; drops, recreates and seeds the database |
| `TrackingLab/Program.cs` | command line: `seed`, `count`, `tracking` (more commands in later phases) |
| `TrackingLab/Checks.cs` | pass/fail recorder; the program exits with code 1 if any check fails |
| `TrackingLab/SqlCapture.cs` | records the SQL text of each command EF Core runs, so demos can prove which SQL a call produced |
| `TrackingLab/IdentityResolutionDemo.cs` | Phase 2: one row = one object per context |
| `TrackingLab/TrackedVsNotTrackedDemo.cs` | Phase 2: what is tracked, what `SaveChanges` does with each kind of entity |

## How to run Phase 1

Start a throwaway SQL Server (separate from the lab containers of earlier pieces; the password is for this
local container only):

```powershell
docker run -d --name track-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14339:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Wait about 20 seconds. Then set the connection string for this PowerShell window and run the seed:

```powershell
$env:TRACKINGLAB_CONNECTION = "Server=localhost,14339;Database=TrackingLab;User Id=sa;Password=Lab!Passw0rd#7;TrustServerCertificate=True;Encrypt=True"
cd "Day-10/piece 41/TrackingLab"
dotnet run -- seed
```

Expected: `Seeded. Quotes rows = 10000`. Check again any time with `dotnet run -- count`.

Clean up when the whole piece is finished:

```powershell
docker rm -f track-lab
```

## What the Phase 1 code teaches

- **The DbContext is the unit of work and it owns the change tracker.** One context instance means one tracker.
  A web app creates one context per request (scoped lifetime), so the tracker never grows without limit.
- **The entity is an ordinary class.** EF Core copies each property's value when it loads a row (a snapshot) and
  compares later to find what changed. Phase 2 shows this in action.
- **The connection string is not in the code.** It comes from `TRACKINGLAB_CONNECTION`. A connection string
  carries a password, so it belongs in the environment or a secret store.
- **`EnsureCreated` instead of migrations.** This is a throwaway lab database. A real schema uses migrations that
  you review before running them.
- **A fixed random seed (42).** The data is the same on every run, so measurements in Phase 3 are comparable.
- **Rows about 277 bytes wide.** Tiny rows would hide the cost of tracking; realistic rows show it.

## Phase 2: how to run it

With the container from Phase 1 running and the environment variable set in the same PowerShell window:

```powershell
cd "Day-10/piece 41/TrackingLab"
dotnet run -- tracking
```

Expected: 17 lines starting with `PASS` and the last line `Summary: 17 passed, 0 failed`. A line starting with
`FAIL` means a claim did not hold; the program then exits with code 1. You can run it as often as you like:
the edit demos run inside a transaction that is rolled back.

## Phase 2 results (measured, SQL Server 2022 in Docker, EF Core 10.0.0)

Identity resolution, one `DbContext` unless stated:

| Scenario | Result |
|---|---|
| Tracking query for the same row twice | 2 SQL commands ran, but both results are the same object (`ReferenceEquals` true) |
| `AsNoTracking()` query for the same row twice | 2 different objects with equal values (`ReferenceEquals` false) |
| Edit a tracked entity without saving, then query the row again | the query returns the same object and it still carries the unsaved edit; the database still holds the original text |
| Same row through two different contexts | two different objects: identity is per context, not global |

What is tracked, and what `SaveChanges()` does:

| Case | Tracked entries | Result |
|---|---|---|
| Tracking query, 100 rows | 100, all `Unchanged` | |
| `AsNoTracking()` query, 100 rows | 0 | |
| `Select` into an anonymous type, 100 rows | 0 | a projection is not an entity |
| Tracked entity, change `Text` | state `Modified`, only `Text` flagged | `SaveChanges` saved 1 row; the `UPDATE` sets only `[Text]` |
| `AsNoTracking()` entity, change `Text` | 0 | `SaveChanges` returned 0, sent no `UPDATE`; the edit was silently lost |
| `AsNoTracking()` entity, `Attach`, then change `Text` | tracked | 1 row saved; the `UPDATE` sets only `[Text]` |
| `AsNoTracking()` entity, change `Text`, `Update()` | tracked, all properties flagged | 1 row saved; the `UPDATE` sets `[Text]`, `[Author]` and `[OwnerId]` (the three columns the check looks for; every column is expected, I did not check the rest) |

## What the Phase 2 code teaches

- **Identity resolution is per context and it does not skip the query.** The database is asked every time;
  EF Core reuses the object it already holds for that primary key. That is why one row is one object inside a
  context, and why two contexts give two objects.
- **A tracked entity wins over the database.** If you edit an entity and then query the same row again, you get
  your unsaved edit back, not the database value. Long-lived contexts can therefore show stale or half-edited data.
- **The tracker finds changes by comparing snapshots.** `DetectChanges` compares each property with the copy taken at
  load time. `SaveChanges` calls it for you. That comparison is part of the cost of tracking, which Phase 3 measures.
- **A tracked change writes only what changed.** One edited property gives an `UPDATE` with one column.
- **An untracked entity is invisible to `SaveChanges`.** Editing it and saving does nothing and raises no error.
  This is the main trap of `AsNoTracking()`: use it for reads, not for read-then-edit.
- **`Attach` versus `Update`.** `Attach` then edit sends only the changed column. `Update` marks every property
  modified and sends every column, because EF Core cannot know what changed.
- **A projection is also untracked.** `Select(q => new { q.Id, q.Author })` returns no entities, so nothing is tracked.

## What if I change X? (Phase 2)

| Change | Result |
|---|---|
| Remove the transaction rollback | the edits stay in the database and the next run no longer starts from the seed data |
| Use one long-lived `DbContext` for the whole app | every entity ever read stays tracked, memory grows, and re-queries can return stale in-memory values |
| Call `AsNoTracking()` and then `SaveChanges()` | the edit is lost silently (check B) |
| Replace `Attach` with `Update` | works, but every column is written on every save |
| Set `QueryTrackingBehavior.NoTracking` on the context | all queries on it should behave like `AsNoTracking()`, and edits then need `Attach` or a tracking query (not tested in this lab) |

## Interview questions (Phase 2)

**Q: What is identity resolution?**
A: Inside one `DbContext`, a row with a given primary key is represented by exactly one object. If a query returns a row EF Core already tracks, it returns the existing object instead of creating a new one.

**Q: A user edits a field, then your code re-queries the same row and shows the old value, or the new one. Which, and why?**
A: The unsaved new value, because the tracker keeps the object it already has and does not overwrite it with the database value. This only happens with tracking queries in the same context.

**Q: Why did my `SaveChanges()` return 0 although I changed an entity?**
A: The entity probably came from an `AsNoTracking()` query, so the context does not know about it. Use a tracking query, or `Attach` it before editing.

**Q: Why not always use `Update()`?**
A: It marks every column modified, so every save sends the whole row, and it hides which fields really changed.

## Python comparison

SQLAlchemy has the same idea under another name: the `Session` holds an identity map (one object per primary
key) and tracks changes until `commit()`. `session.query(...)` returns tracked objects, like EF Core's default.
The closest read-only habit is querying columns instead of full entities, or using `expunge`/detached objects.
EF Core makes the choice explicit per query with `AsNoTracking()`.

## Limitations (so far)

- Seeding drops and recreates the `TrackingLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- Numbers for Phases 2 to 4 do not exist yet.
