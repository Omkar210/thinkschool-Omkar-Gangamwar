-- EVIDENCE: which locks does each isolation level KEEP after a plain SELECT?
-- One session only. Run connected to IsoLab (needs the locking READ COMMITTED, so RCSI must be OFF;
-- on Azure run 07-rcsi-azure-behaviour.sql section "turn RCSI off" first).
--
-- Idea: a level prevents an anomaly by holding a lock longer. We ask the server what locks this
-- session still owns while its transaction is open, using sys.dm_tran_locks.
--
--   request_mode S       = shared lock (a reader's lock on a row)
--   request_mode RangeS-S = shared lock on a key AND on the gap before it (blocks inserts in the gap)
--   resource_type KEY    = a row in an index

EXEC dbo.ResetLab;
GO

PRINT '--- READ COMMITTED: expect NO key locks left (reader lets go as soon as it has read) ---';
SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
BEGIN TRANSACTION;
SELECT COUNT(*) AS OrdersForCustomer1 FROM dbo.Orders WHERE CustomerId = 1;
SELECT resource_type, request_mode, COUNT(*) AS LockCount
FROM sys.dm_tran_locks
WHERE request_session_id = @@SPID AND resource_database_id = DB_ID() AND resource_type = 'KEY'
GROUP BY resource_type, request_mode;
COMMIT TRANSACTION;
GO

PRINT '--- REPEATABLE READ: expect S locks on the rows it read (blocks UPDATE, but not new INSERTs) ---';
SET TRANSACTION ISOLATION LEVEL REPEATABLE READ;
BEGIN TRANSACTION;
SELECT COUNT(*) AS OrdersForCustomer1 FROM dbo.Orders WHERE CustomerId = 1;
SELECT resource_type, request_mode, COUNT(*) AS LockCount
FROM sys.dm_tran_locks
WHERE request_session_id = @@SPID AND resource_database_id = DB_ID() AND resource_type = 'KEY'
GROUP BY resource_type, request_mode;
COMMIT TRANSACTION;
GO

PRINT '--- SERIALIZABLE: expect RangeS-S locks (rows AND the gaps between them, blocks INSERT too) ---';
SET TRANSACTION ISOLATION LEVEL SERIALIZABLE;
BEGIN TRANSACTION;
SELECT COUNT(*) AS OrdersForCustomer1 FROM dbo.Orders WHERE CustomerId = 1;
SELECT resource_type, request_mode, COUNT(*) AS LockCount
FROM sys.dm_tran_locks
WHERE request_session_id = @@SPID AND resource_database_id = DB_ID() AND resource_type = 'KEY'
GROUP BY resource_type, request_mode;
COMMIT TRANSACTION;
GO

SET TRANSACTION ISOLATION LEVEL READ COMMITTED;
GO
