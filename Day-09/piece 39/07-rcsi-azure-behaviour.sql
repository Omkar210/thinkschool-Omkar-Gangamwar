-- AZURE BEHAVIOUR: READ_COMMITTED_SNAPSHOT (RCSI).
-- Azure SQL Database has RCSI ON by default. This script lets you flip it on Docker and see why
-- "READ COMMITTED" behaves differently there.
--
-- Run each section connected to IsoLab. The ALTER needs the database to be otherwise idle;
-- WITH ROLLBACK IMMEDIATE disconnects other sessions in IsoLab, so use it only on this lab.

-- ===== Section 1: turn RCSI ON =====
ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT ON WITH ROLLBACK IMMEDIATE;
GO
SELECT name, is_read_committed_snapshot_on FROM sys.databases WHERE name = DB_NAME();
GO

-- Now re-run the dirty-read pair at READ COMMITTED:
--   Session A: 03-dirty-read-A.sql
--   Session B: sqlcmd ... -v LEVEL="READ COMMITTED" -i 03-dirty-read-B.sql
-- Expected with RCSI ON: B does NOT wait and reads 1000 (the last committed value, taken from the
-- version store in tempdb/PVS). Compare with RCSI OFF, where B waited ~12 seconds.
--
-- Also re-run 04-non-repeatable-read-A/B at READ COMMITTED: the anomaly STILL happens, because RCSI
-- gives each STATEMENT a fresh snapshot, not each transaction. Versioning removed the blocking,
-- not the anomaly.

-- ===== Section 2: turn RCSI OFF again (to get the textbook behaviour back) =====
-- ALTER DATABASE CURRENT SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE;
-- GO
