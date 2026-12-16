# Day 9, piece 39: isolation levels and the three read anomalies

Assignment: open two sessions, reproduce a dirty read, a non-repeatable read and a phantom read,
and show the lowest isolation level that prevents each.

## Result (measured on SQL Server 2022 in Docker, RCSI off)

| Anomaly | Reproduced at | Lowest level that prevents it | How it prevents it |
|---|---|---|---|
| Dirty read | `READ UNCOMMITTED` (B read 500, then A rolled back to 1000) | `READ COMMITTED` | B waited 11,019 ms for A's lock, then read 1000 |
| Non-repeatable read | `READ COMMITTED` (A read 1000 then 1100) | `REPEATABLE READ` | B's UPDATE waited 5,989 ms; A read 1000 twice |
| Phantom read | `REPEATABLE READ` (A counted 3 then 4) | `SERIALIZABLE` | B's INSERT waited 6,014 ms; A counted 3 twice |

Each level prevents everything the level below it prevents, plus one more anomaly.

Lock evidence from `06-lock-evidence.sql` after a plain `SELECT` inside a transaction:

| Level | Locks still held | Meaning |
|---|---|---|
| `READ COMMITTED` | none | reader lets go at once, so a later change slips in |
| `REPEATABLE READ` | 3 `S` key locks | the 3 rows it read are frozen, but new rows can still be inserted |
| `SERIALIZABLE` | `RangeS-S` key locks (5 on a fresh database, 8 after many resets) | the rows and the gaps between them are frozen, so inserts are blocked too. The count varies with how many index entries sit in or next to the range (my guess: leftover ghost rows from earlier deletes; not verified). The lock mode is what matters |

With `READ_COMMITTED_SNAPSHOT` ON (Azure's default), `READ COMMITTED` read 1000 in 0 ms with no wait,
and the non-repeatable read still happened (1000 then 1100).

## Files

| File | Runs on | Purpose |
|---|---|---|
| `01-create-database.sql` | Docker only | creates `IsoLab`, RCSI off |
| `02-tables-and-reset.sql` | Docker and Azure | tables, index, `dbo.ResetLab` |
| `03-dirty-read-A.sql` / `-B.sql` | both | writer A, reader B |
| `04-non-repeatable-read-A.sql` / `-B.sql` | both | reader A, writer B |
| `05-phantom-read-A.sql` / `-B.sql` | both | reader A, inserter B |
| `06-lock-evidence.sql` | both (RCSI off) | which locks each level keeps |
| `07-rcsi-azure-behaviour.sql` | both | flips RCSI to show Azure's behaviour |
| `AZURE.md` | Azure | creating the database, firewall, running, cleanup |

## How to run it (Docker)

Run from the repository root in PowerShell. The password is the throwaway one for this local container only.

```powershell
docker run -d --name iso-lab -e ACCEPT_EULA=Y -e "MSSQL_SA_PASSWORD=Lab!Passw0rd#7" -p 14337:1433 mcr.microsoft.com/mssql/server:2022-latest
```

Wait about 20 seconds, then copy the scripts in and build the database:

```powershell
docker cp "Day-09/piece 39/." iso-lab:/lab
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -i /lab/01-create-database.sql
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -d IsoLab -i /lab/02-tables-and-reset.sql
```

### Two sessions

Open two PowerShell tabs. In each experiment, start tab 1 (session A) and then tab 2 (session B) within
about two seconds. B waits 3 seconds on its own so A is already inside its transaction.
A must still be running when B reads. If you let A finish before starting B, B reads the final committed
value (1000) and no anomaly shows. A holds its transaction for 10 to 15 seconds, so B has a window of
roughly 3 to 10 seconds after A starts.

Experiment 1, dirty read. Repeat tab 2 with `READ UNCOMMITTED`, then `READ COMMITTED`:

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -i /lab/03-dirty-read-A.sql
```

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -v "LEVEL=READ UNCOMMITTED" -i /lab/03-dirty-read-B.sql
```

Experiment 2, non-repeatable read. Level goes on session A. Run once with `READ COMMITTED`, once with `REPEATABLE READ`:

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -v "LEVEL=READ COMMITTED" -i /lab/04-non-repeatable-read-A.sql
```

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -i /lab/04-non-repeatable-read-B.sql
```

Experiment 3, phantom read. Level goes on session A. Run with `REPEATABLE READ`, then `SERIALIZABLE`:

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -v "LEVEL=REPEATABLE READ" -i /lab/05-phantom-read-A.sql
```

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d IsoLab -i /lab/05-phantom-read-B.sql
```

Lock evidence (one tab only):

```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -W -d IsoLab -i /lab/06-lock-evidence.sql
```

Clean up when finished:

```powershell
docker rm -f iso-lab
```

## The concept

A transaction is "all or nothing" (atomic). Isolation is the other half of the story: what a transaction
is allowed to see of other transactions that are running at the same moment. Perfect isolation
(`SERIALIZABLE`) behaves as if transactions ran one after another, but it makes sessions wait for each
other. Lower levels let sessions overlap more, which is faster and also allows the anomalies.

SQL Server uses locks to enforce a level. Writers always take an exclusive lock on rows they change and
hold it until commit. The levels differ only in how long a **reader** keeps its shared lock:

| Level | Reader's lock |
|---|---|
| `READ UNCOMMITTED` | takes no lock, ignores writers' locks |
| `READ COMMITTED` | waits for writers; releases right after reading |
| `REPEATABLE READ` | keeps locks on the rows it read until the transaction ends |
| `SERIALIZABLE` | also locks the gaps (key ranges) it searched until the transaction ends |

## The three anomalies in one line each

- Dirty read: you read a change that was never committed (and may be rolled back).
- Non-repeatable read: you read the same row twice and it changed in between (someone committed an UPDATE).
- Phantom read: you run the same range query twice and a new row appeared (someone committed an INSERT).

## Python comparison

In FastAPI with SQLAlchemy you pick the level on the engine or per connection:
`create_engine(url, isolation_level="REPEATABLE READ")`. In EF Core there is no per-`DbContext` setting.
You write `await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead);`.
If you never do either, `SaveChanges()` runs in a transaction at the database default, which is
`READ COMMITTED`. Behaviour of that default differs by database: locking on Docker/on-prem, row versioning on Azure.

## What if I change X?

| Change | Result |
|---|---|
| Remove the `WAITFOR DELAY` from A | A finishes before B starts, so no anomaly can show |
| Make B an explicit `BEGIN TRAN` without commit | B holds its lock and A waits on B |
| Drop `IX_Orders_CustomerId` | `SERIALIZABLE` still works but locks the whole table, so B waits on any insert |
| Switch RCSI on | `READ COMMITTED` readers stop waiting; non-repeatable read still happens |
| Use `SERIALIZABLE` in both sessions with a bad access order | possible deadlock; SQL Server kills one session with error 1205 |

## Interview questions

**Q: Name the three read anomalies and the level that stops each.**
A: Dirty read stops at `READ COMMITTED`, non-repeatable read at `REPEATABLE READ`, phantom read at `SERIALIZABLE`. Each level includes the protections of the one below.

**Q: Why can `REPEATABLE READ` not stop phantoms?**
A: It locks rows it has already read. A phantom is a row that did not exist yet, so there was nothing to lock. `SERIALIZABLE` adds range locks on the gaps.

**Q: Your API works locally but behaves differently on Azure SQL. Why might that be?**
A: Azure SQL Database has `READ_COMMITTED_SNAPSHOT` on by default, so `READ COMMITTED` reads the last committed version instead of waiting. Local SQL Server uses locking unless you enable it.

**Q: Why not run everything at `SERIALIZABLE`?**
A: More locks held longer means more waiting, lower throughput and more deadlocks. Use the lowest level that keeps the business rule correct.

## If this happens to you (playbook)

| Symptom | Likely cause | First check |
|---|---|---|
| Total is wrong in a report that reads twice | non-repeatable read or phantom | the transaction's isolation level; `SELECT ... FROM sys.dm_exec_sessions` shows `transaction_isolation_level` |
| Queries hang for no clear reason | a reader waiting on an uncommitted writer | `sys.dm_tran_locks` and `sys.dm_os_waiting_tasks` |
| Error 1205 deadlock victim | two sessions waiting on each other | retry the transaction; keep access order consistent |
| "Ghost" value that no table contains | dirty read from `NOLOCK` or `READ UNCOMMITTED` | search for `WITH (NOLOCK)` in queries |

## Check your understanding

1. In experiment 1, why did B read 1000 at `READ COMMITTED` and not 500? What did it do first?
2. A transaction at `REPEATABLE READ` selects Alice, and B tries to update Bob. Does B wait? Why?
3. Why did `SERIALIZABLE` show more range locks (5 for me, 8 for you) than the 3 matching rows?
4. With RCSI on, B no longer waits at `READ COMMITTED`. Why does the non-repeatable read still happen?
5. Which anomaly would still need `SERIALIZABLE` even if you set `REPEATABLE READ` everywhere?

## Limitations

- Timing uses `WAITFOR DELAY`, so you must start B within about two seconds of A. Start both quickly or increase the delays.
- Only the three read anomalies are shown. `SNAPSHOT` isolation, lost updates and write skew are not demonstrated.
- Azure results in `AZURE.md` are measured on a real Azure SQL Database for the dirty read and non-repeatable read; the phantom read was not run on Azure. The `is_read_committed_snapshot_on` value on the Azure database was not captured, so RCSI being on is inferred from the 0 ms `READ COMMITTED` read.
- No C# changed, so no .NET build or tests were run.
