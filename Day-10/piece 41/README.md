# Day 10, piece 41: EF Core change tracker and `AsNoTracking()`

Assignment: show identity resolution, when entities are tracked and not tracked, and the read-path win of
`AsNoTracking()`. Measure time and allocations on a 10,000-row read with and without tracking.

Status: all 4 phases done (project and seed; identity resolution and tracked vs not tracked; the 10,000-row
measurement; final summary, quiz and limits). Nothing is pushed or merged yet.

## The exercise answer in one place

**The two query variants**
```csharp
// Tracking (the default): every returned entity goes into the change tracker.
List<Quote> tracked = context.Quotes.ToList();

// No tracking: the entities are returned and EF Core forgets them.
List<Quote> untracked = context.Quotes.AsNoTracking().ToList();
```

**Timing and allocation difference** (10,000 rows, Release build, median of 20 runs, SQL Server 2022 in Docker on
the same PC, .NET 10.0.404, EF Core 10.0.0; final end-to-end run):

| | Tracking | `AsNoTracking()` | Difference |
|---|---|---|---|
| Time | 60.5 ms | 45.8 ms | 76% of tracking, about 15 ms faster |
| Allocated | 11.57 MB | 6.12 MB | 53% of the bytes, 5.45 MB less |
| Memory held while the context is alive | 7.31 MB | 4.09 MB | tracker keeps about 3.2 MB |
| Entities in the change tracker | 10,000 | 0 | |

Across four separate runs of the whole command, `AsNoTracking()` took 76% to 84% of the tracking time. The
allocation figures were identical in every run. Times vary by machine; record your own.

**When I would NOT use `AsNoTracking()`:** when I read an entity in order to change it and call `SaveChanges()`,
because an untracked entity is invisible to the change tracker and the edit is silently lost.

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
| 3 | All three variants send identical SQL | `dotnet run -c Release -- measure` | passed (after fixing my own parser, see "Bugs found in my measurement code") |
| 3 | Every measured run read exactly 10,000 rows | same command | passed: 60 runs checked |
| 3 | Tracking query tracks 10,000 entities, both no-tracking variants track 0 | same command | passed: 10000, 0, 0 |
| 3 | `AsNoTracking` allocates fewer bytes than tracking (median) | same command | passed: 6.12 MB against 11.57 MB |
| 3 | Time, allocations, Gen0 GCs, retained memory, three variants | same command, 3 separate runs | measured: see "Phase 3 results"; `Summary: 4 passed, 0 failed` in all 3 runs |
| 4 | Final end-to-end run on a fresh container, Release build: `seed`, `tracking`, `measure` | the three commands in order | `seed` 10,000 rows, exit 0; `tracking` 17 passed 0 failed, exit 0; `measure` 4 passed 0 failed, exit 0 |
| 4 | Final summary, mentor Q&A, playbook, quiz, limits | written in this README | the quiz is for you to answer; none of it is graded or run |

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
| `TrackingLab/ReadMeasurement.cs` | Phase 3: the 10,000-row measurement (time, allocated bytes, GC counts, retained memory) |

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

## Phase 3: the two query variants

```csharp
// Variant 1: default, tracking. Every returned entity goes into the change tracker.
List<Quote> tracked = context.Quotes.ToList();

// Variant 2: no tracking. The entities are returned and EF Core forgets them.
List<Quote> untracked = context.Quotes.AsNoTracking().ToList();

// Variant 3 (extra): no tracking, but one object per primary key inside this one query's result.
List<Quote> untrackedWithIdentity = context.Quotes.AsNoTrackingWithIdentityResolution().ToList();
```

All three send the same SQL (checked by the program):
`SELECT [q].[Id], [q].[Author], [q].[CreatedAtUtc], [q].[IsDeleted], [q].[OwnerId], [q].[Text] FROM [Quotes] AS [q]`.
So the whole difference is client-side work after the rows arrive.

## Phase 3: how to run it

Use a Release build. A Debug build is slower and allocates differently, and the program warns you if you forget.

```powershell
cd "Day-10/piece 41/TrackingLab"
dotnet run -c Release -- measure
```

It takes about a minute. Expected: a results table and `Summary: 4 passed, 0 failed`. The time column will differ on
your machine; the allocation and tracked-entity columns should be almost identical to mine.

## Phase 3 results (measured)

Machine: my development PC, SQL Server 2022 in Docker on the same computer (so network time is close to zero),
.NET 10.0.404, EF Core 10.0.0, Release build. Each cell is the median of 20 runs after 3 warm-up runs. Each run
creates a new `DbContext`, reads all 10,000 rows with a synchronous `ToList()` and measures the whole thing.

| Variant | Median time (ms) | Allocated (MB) | Gen0 GCs | Gen1 / Gen2 GCs | Entities tracked |
|---|---|---|---|---|---|
| Tracking (default) | 56.3 to 60.6 | 11.57 | 1 | 0 / 0 | 10,000 |
| `AsNoTracking()` | 43.8 to 50.8 | 6.12 | 1 | 0 / 0 | 0 |
| `AsNoTrackingWithIdentityResolution()` | 59.7 to 69.6 | 11.58 | 2 | 0 / 0 | 0 |

The time cells show the lowest and highest median of three separate runs of the whole command (60.6, 56.3, 57.8 for
tracking; 50.8, 43.8, 44.3 for `AsNoTracking`; 69.6, 60.5, 59.7 for identity resolution). Allocation figures were the
same in all three runs.

Relative to the tracking query:

| Variant | Time | Allocated bytes |
|---|---|---|
| `AsNoTracking()` | 84%, 78%, 77% of tracking (three runs); about 10 to 14 ms faster | 53% (5.45 MB less) |
| `AsNoTrackingWithIdentityResolution()` | 115%, 107%, 103% of tracking | 100% (no saving) |

Memory still held while the context and the 10,000-entity list are alive (median of 5 runs, the same in every run
of the command to within 0.01 MB):

| Variant | Memory held |
|---|---|
| Tracking (default) | 7.31 MB |
| `AsNoTracking()` | 4.09 MB (the 10,000 `Quote` objects themselves) |
| `AsNoTrackingWithIdentityResolution()` | 4.09 MB |

The change tracker itself keeps about 3.2 MB for these 10,000 entities: roughly 340 bytes per tracked entity
(entry object plus property snapshot), on top of the entities.

## What the Phase 3 numbers teach

- **Tracking costs memory and time on every row you read.** For 10,000 rows of this shape, tracking allocated
  about 1.9 times as many bytes and took roughly 20 to 30 percent longer, and it keeps about 3.2 MB alive until the
  context is disposed.
- **The saving is client-side only.** The SQL is identical, so the database does the same work. If the query is slow
  because of the database (a scan, a missing index), `AsNoTracking()` will not fix it.
- **The win scales with the number of rows.** Here it is roughly 10 to 14 ms and 5.5 MB per 10,000 rows. For a query that
  returns 20 rows the difference is too small to measure; use it as a habit for read-only queries, not as a headline
  optimisation.
- **`AsNoTrackingWithIdentityResolution()` is not a free middle option.** It allocated as much as the tracking query and
  was not faster, because it builds a temporary identity map for the duration of the query. Use it only when
  one query result can contain the same row several times (for example joins and `Include`) and you need them to be
  one object each, but you still do not want a tracker.
- **Allocation is more trustworthy than time.** The allocation figures were the same in every run. The time figures
  moved by several milliseconds between runs and single runs ranged from about 38 to 119 ms, so the program asserts
  only allocation and prints time without asserting it.

## Bugs found in my measurement code (and fixed before reporting)

The first run of `measure` printed two wrong results. They are recorded here because the lesson is part of the work.

1. **The identical-SQL check failed.** The check compared log messages that contained the command duration
   (`Executed DbCommand (36ms)`), which differs between runs. The parser now keeps only the SQL lines. The three
   variants do send identical SQL.
2. **The retained-memory figure for `AsNoTracking()` was 0.02 MB.** That is impossible for 10,000 entities. The
   measurement loop was in one method, and an unoptimised method can keep the previous iteration's list reachable while
   the next baseline is taken, so the entities were counted as "already there". Each run now happens in its own
   `NoInlining` method. The corrected figure is 4.09 MB.

## When NOT to use `AsNoTracking()` (the one line for the exercise)

Do not use it when you will modify the entities you just read and call `SaveChanges()`: untracked entities are
invisible to the change tracker, so the edit is silently lost (Phase 2, check B).

## What if I change X? (Phase 3)

These rows are expectations from how EF Core works. I did not measure any of them in this lab; try them yourself
and compare with the table above.

| Change | Result |
|---|---|
| Read 100 rows instead of 10,000 | the absolute difference shrinks to well under a millisecond; hard to measure |
| Read only `Id` and `Author` with `Select` | the `Select` projection is already untracked, so `AsNoTracking()` adds nothing (and the SQL reads fewer columns, the larger win) |
| Run in Debug | slower, and the allocation numbers differ; the program prints a warning |
| Put the database on another server | database time grows, so the percentage saved by `AsNoTracking()` shrinks |
| Use `ToListAsync()` | similar allocations plus the async state machine; I used the synchronous call so the counters stay clean |
| Keep one `DbContext` open and read many times | the tracker keeps growing; call `ChangeTracker.Clear()` or use a new context |

## Interview questions (Phase 3)

**Q: What does `AsNoTracking()` actually save?**
A: The client-side bookkeeping: a tracker entry and a property snapshot per entity, plus the identity lookup. In my test that was about 5.5 MB of allocations and 10 to 14 ms for 10,000 rows. The SQL does not change.

**Q: When would you not use it?**
A: When you read an entity in order to change it and save it. The change tracker is how `SaveChanges()` finds the change.

**Q: A teammate puts `AsNoTracking()` on every query "for speed". What do you say?**
A: It is a good default for read-only endpoints, but measure first for small queries, and make sure no code path reads an entity with it and then edits and saves that entity. Also check that the real cost is not in the database.

**Q: Why did you report the median and not the average?**
A: Single runs varied from 38 to 119 ms. One slow run (a GC pause, another process) would drag an average; the median ignores it.

## Python comparison

SQLAlchemy has the same idea under another name: the `Session` holds an identity map (one object per primary
key) and tracks changes until `commit()`. `session.query(...)` returns tracked objects, like EF Core's default.
The closest read-only habit is querying columns instead of full entities, or using `expunge`/detached objects.
EF Core makes the choice explicit per query with `AsNoTracking()`.

## If this happens to you (playbook)

| Symptom | Likely cause | What to do |
|---|---|---|
| `SaveChanges()` returns 0 after I edited an entity | the entity came from an `AsNoTracking()` query (or a projection), so it is not tracked | read it with a tracking query, or `Attach` it before the edit. Log the SQL (`LogTo`) to confirm no `UPDATE` ran. |
| A re-query shows my unsaved edit, not the database value | identity resolution: the tracked object wins | expected. Use `AsNoTracking()` for a fresh read, or a new context, or `entry.Reload()`. |
| Memory grows in a long-running service | one long-lived `DbContext` keeps every entity it ever read | use a short-lived context (per request or per unit of work); in batch jobs call `ChangeTracker.Clear()` between batches. |
| Read endpoint is slow | tracking may be part of it, but the database is often the real cost | look at the SQL and the plan first; measure with and without `AsNoTracking()` before claiming a win. |
| Duplicate objects for one row in a no-tracking query with joins or `Include` | plain `AsNoTracking()` does not do identity resolution | use `AsNoTrackingWithIdentityResolution()`, and accept that it costs about as much as tracking (Phase 3). |
| My benchmark gives odd numbers | Debug build, no warm-up, one run, or garbage left from the last run | Release build, warm up, repeat, report the median, and check any number that looks impossible. |

## Quiz (answer in your own words; answers are not in this file)

1. In one context you query row 7 twice with tracking. How many SQL commands run, and how many objects do you get?
2. You edit a tracked entity and then run `Where(q => q.Id == 7).ToList()` again before saving. Which `Text` do you see?
3. Why did `AsNoTracking()` plus `SaveChanges()` return 0 and raise no error?
4. After `Attach(entity)` you change one property. Which columns appear in the `UPDATE`? What changes if you use `Update(entity)`?
5. The three variants send identical SQL. Where does the 5.45 MB difference come from?
6. Why is `AsNoTrackingWithIdentityResolution()` not cheaper than tracking in the table?
7. A query returns 20 rows. Would you expect to see the same relative saving? What would you check first?
8. Which number in the Phase 3 table would you trust more across machines, time or allocated bytes, and why?

## Limitations

- Measured on one development PC with SQL Server in Docker on the same machine. There is no network latency, so
  the database part is small and the client-side saving looks larger than it would against a remote server.
- One table, one row shape (about 277 bytes of `Text`, six columns), no navigation properties, no `Include`. Wider
  rows, many columns or joins change the numbers; I did not test them.
- Synchronous `ToList()` only. `ToListAsync()` was not measured.
- Time is noisy (single runs from about 38 to 127 ms); only the median of 20 runs is reported, and only allocation
  is asserted by the program.
- `AsNoTrackingWithIdentityResolution()` was measured on a query with no duplicate rows, so its identity map never
  had a hit; a join with duplicates could behave differently.
- I used `GC.GetTotalAllocatedBytes(precise: true)` and a hand-written loop, not BenchmarkDotNet, to avoid adding a
  package. It is good enough for a 20-percent effect on a 10,000-row read; it is not a substitute for a benchmark
  library when differences are small.
- Seeding drops and recreates the `TrackingLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- The `System.Security.Cryptography.Pkcs` 9.0.4 vulnerability warnings (see "Known warnings") are still open.

## Cleanup

```powershell
docker rm -f track-lab
Remove-Item Env:TRACKINGLAB_CONNECTION
```
