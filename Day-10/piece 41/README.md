# Day 10, piece 41: EF Core change tracker and `AsNoTracking()`

Assignment: show identity resolution, when entities are tracked and not tracked, and the read-path win of
`AsNoTracking()`. Measure time and allocations on a 10,000-row read with and without tracking.

Status: Phase 1 of 4 done (project and seed). Phases 2 to 4 are listed below as not run yet.

## Test and result log

This table is updated at the end of every phase. A row says what was run, the actual result, and whether it
passed. "Not run" means it has not been run, not that it passed.

| Phase | What was checked | How | Result |
|---|---|---|---|
| 1 | Project builds | `dotnet build` | passed: 0 errors, 4 warnings (see "Known warnings") |
| 1 | Seed inserts exactly 10,000 rows | `dotnet run -- seed` (exit code 0) | passed: `Seeded. Quotes rows = 10000` |
| 1 | Seed data shape | SQL: `COUNT`, `COUNT(DISTINCT Author)`, `MIN/MAX(Id)`, `AVG(DATALENGTH(Text))` | 10,000 rows, 500 authors, Id 1 to 10000, Text about 277 bytes |
| 2 | Identity resolution | not run | |
| 2 | Tracked vs not tracked, states, `SaveChanges` behaviour | not run | |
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
| `TrackingLab/Program.cs` | command line: `seed`, `count` (more commands in later phases) |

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

## Python comparison

SQLAlchemy has the same idea under another name: the `Session` holds an identity map (one object per primary
key) and tracks changes until `commit()`. `session.query(...)` returns tracked objects, like EF Core's default.
The closest read-only habit is querying columns instead of full entities, or using `expunge`/detached objects.
EF Core makes the choice explicit per query with `AsNoTracking()`.

## Limitations (so far)

- Seeding drops and recreates the `TrackingLab` database each time; it is meant only for a throwaway server.
- The Docker container password is the lab password for local containers only.
- Numbers for Phases 2 to 4 do not exist yet.
