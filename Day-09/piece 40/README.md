# Day 9, piece 40: reproduce and resolve a deadlock

Assignment: force a classic two-resource deadlock across two sessions, capture the deadlock graph, and fix
it with consistent lock ordering.

## Result (measured on SQL Server 2022 in Docker)

| Run | Session A | Session B | Outcome |
|---|---|---|---|
| Repro: A locks Accounts then Orders, B locks Orders then Accounts | error 1205, rolled back (victim) | committed | one transaction lost |
| Fix: both lock Accounts then Orders | committed after 10,030 ms | committed after 8,922 ms (it waited for A) | both succeeded, no new graph captured |

Victim message (as printed by session A):
`Transaction (Process ID 54) was deadlocked on lock resources with another process and has been chosen as the deadlock victim. Rerun the transaction.`

Which session becomes the victim can differ between runs. SQL Server picks the one that is cheaper to roll back
(here A's log use was 240 bytes versus B's 256). Do not rely on a particular one losing.

Final data after the fix: Alice's balance 970 (1000 minus 10 minus 20), so both updates were applied.
After the repro only B's changes survived: balance 980 (1000 minus 20), `PaidByB`.

## The deadlock graph (from Extended Events)

Summary table from `05-read-graph.sql`, Part 2:

| Process | Session | Outcome | Waiting for |
|---|---|---|---|
| process98042b468 | 54 (A) | VICTIM (rolled back) | `KEY ... Orders` |
| process990c288c8 | 75 (B) | survivor | `KEY ... Accounts` |

The cycle, Part 3 (who owns each lock and who waits for it):

| Locked object | Owner | Waiter |
|---|---|---|
| `DeadlockLab.dbo.Orders` (X) | process990c288c8 (B) | process98042b468 (A) |
| `DeadlockLab.dbo.Accounts` (X) | process98042b468 (A) | process990c288c8 (B) |

Read it as a circle: A owns Accounts and waits for Orders, B owns Orders and waits for Accounts.
That circle is the deadlock. The raw XML (`<deadlock><victim-list>...`) is Part 1 of the same file; save
it as a `.xdl` file and SSMS draws it as the familiar two-ovals picture.

## Files

| File | Runs on | Purpose |
|---|---|---|
| `01-setup.sql` | Docker | creates `DeadlockLab` |
| `02-tables.sql` | Docker and Azure | two tables, one row each, `dbo.ResetLab` |
| `03-capture-graph.sql` | Docker | starts Extended Events session `DeadlockCapture` |
| `04-deadlock-A.sql` / `-B.sql` | Docker and Azure | the repro: opposite lock order |
| `05-read-graph.sql` | Docker | reads the captured graph: raw XML, process table, lock-cycle table |
| `06-fixed-A.sql` / `-B.sql` | Docker and Azure | the fix: same lock order in both |

## How to run it (Docker)

Reuses the `iso-lab` container from piece 39 (it only needs to be running). The lab password is the
throwaway one for local containers.

```powershell
docker cp "Day-09/piece 40/." iso-lab:/lab40
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -i /lab40/01-setup.sql
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -d DeadlockLab -i /lab40/02-tables.sql
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -i /lab40/03-capture-graph.sql
```

Repro: two PowerShell tabs. Start tab 1 first, then tab 2 within 5 seconds. Both sessions pause 10 seconds,
so the crossing is certain. The victim gets error 1205 about 5 seconds after the cross (SQL Server checks for
deadlocks about every 5 seconds).

Tab 1:
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d DeadlockLab -i /lab40/04-deadlock-A.sql
```

Tab 2:
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d DeadlockLab -i /lab40/04-deadlock-B.sql
```

Read the graph (one tab; `-y 0` stops sqlcmd cutting the XML, so do not add `-W`):
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -y 0 -i /lab40/05-read-graph.sql
```

Fix: the same two tabs, with the `06` files.

Tab 1:
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d DeadlockLab -i /lab40/06-fixed-A.sql
```

Tab 2:
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -h -1 -W -d DeadlockLab -i /lab40/06-fixed-B.sql
```

Clean up the lab objects when done (not the container, which is piece 39's):
```powershell
docker exec iso-lab /opt/mssql-tools18/bin/sqlcmd -S localhost -U sa -P "Lab!Passw0rd#7" -C -b -Q "DROP EVENT SESSION DeadlockCapture ON SERVER; ALTER DATABASE DeadlockLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE DeadlockLab;"
```

## The concept

A deadlock is a circular wait. Session A holds lock 1 and wants lock 2. Session B holds lock 2 and wants
lock 1. Nobody can ever proceed, because each waits for something only the other can release. Waiting
forever is not acceptable in a database, so SQL Server runs a deadlock monitor about every 5 seconds. When
it finds a cycle it chooses a victim (the transaction that is cheaper to undo), rolls it back, and raises
error 1205 in that session. The other session continues.

It needs all of these at once: two resources, two sessions, locks held while waiting for more locks, and
opposite order. Remove any one and there is no deadlock.

## Why the fix works (one line)

If every transaction takes the locks in the same order (Accounts, then Orders), whoever gets the first lock
also gets the second without competition, and the other session waits at its first statement holding nothing,
so nobody can be waiting for it and no cycle can form.

## Python comparison

In SQLAlchemy a deadlock arrives as an `OperationalError` wrapping the driver's 1205. The standard pattern is
`try / except` around the whole transaction with a few retries. In C# with EF Core it is a `DbUpdateException`
whose inner `SqlException.Number == 1205`. Same answer in both: catch 1205 and rerun the whole transaction
(not just the failed statement, because SQL Server already rolled it back).

## What if I change X?

| Change | Result |
|---|---|
| Remove the `WAITFOR DELAY` from both | the sessions usually finish before they cross; deadlock becomes rare and random (the dangerous kind) |
| Make both sessions touch one table only | no second resource, so no deadlock; one just waits |
| Add retry on 1205 without fixing the order | works, but you still burn the work of the victim and the deadlocks keep happening |
| Use `SET DEADLOCK_PRIORITY LOW` in one session | that session becomes the victim every time; it does not remove the deadlock |
| Use `UPDLOCK` on the first read in a read-then-write pattern | prevents the other classic deadlock (two sessions both reading, then both upgrading) |

## Interview questions

**Q: What causes a deadlock, and how does SQL Server resolve it?**
A: Two sessions each hold a lock the other needs. The deadlock monitor finds the cycle, rolls back the victim (the cheaper transaction) and sends it error 1205. The other session continues.

**Q: How do you prevent deadlocks?**
A: Access resources in the same order everywhere. Also keep transactions short, avoid user input inside a transaction, use the right indexes so fewer rows are locked, and handle 1205 by retrying.

**Q: Why capture the graph instead of just reading the error?**
A: The error says only that you were the victim. The graph shows the other session, both statements, the two locks and who owns which, so you can find the two code paths that disagree on order.

**Q: Why is retrying not enough?**
A: Retry hides the symptom and costs the victim's work each time. Fix the lock order, then keep the retry as a safety net.

## If this happens to you (playbook)

| Symptom | First check |
|---|---|
| Random 1205 errors in the app log | capture the graph with Extended Events (or read the `system_health` session) |
| You have the graph | find the two `inputbuf` statements, and the two `keylock` objects; the code paths take them in opposite order |
| Order is the same everywhere but it still deadlocks | look for a read-then-write pattern (shared lock, then upgrade to exclusive) and for missing indexes causing scans that lock more rows |
| Cannot change the order | shorten the transaction, add `UPDLOCK`, or retry on 1205 |

## Trace flag 1222 (the older way, not run here)

`DBCC TRACEON (1222, -1);` makes SQL Server write each deadlock as text into the error log; read it with
`EXEC sp_readerrorlog;`. It works, but it is server-wide and global, and it is not available on Azure SQL
Database. This lab uses Extended Events instead.

## Check your understanding

1. Name the four conditions that must all be true for this deadlock to happen. Which one did the fix remove?
2. In the graph, why does A own the Accounts lock and wait for Orders, while B does the reverse?
3. After the fix, B still waited about 9 seconds. Why is that not a problem, and what is the difference between waiting and deadlocking?
4. Session A was the victim in my run. Could B be the victim in yours? What decides it?
5. Your app catches 1205 and retries. Why must it rerun the whole transaction and not only the failed UPDATE?

## Limitations

- The repro is timing-based: start both tabs within about 5 seconds, or one finishes before the other begins and nothing deadlocks.
- Only the "opposite lock order" deadlock is shown. Conversion deadlocks (read, then upgrade) and index-lookup deadlocks are described, not demonstrated.
- Extended Events capture was run on SQL Server in Docker only. I have not run any of this on Azure SQL Database; a server-level Extended Events session like this one is not available there, and the database-scoped equivalent was not tested.
- Which session is the victim is not guaranteed.
- No C# changed, so no .NET build or tests were run.
