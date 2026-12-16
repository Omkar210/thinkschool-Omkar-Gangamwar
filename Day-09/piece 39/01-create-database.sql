-- Day-09 / piece 39: isolation levels and read anomalies.
-- File 01 (DOCKER ONLY): create the scratch database.
--
-- Run it connected to master. Do NOT run it on Azure SQL Database: there you create the database
-- with the Azure CLI instead (see AZURE.md), because Azure SQL Database does not allow switching
-- databases with USE and creates databases through the portal, CLI or ARM.
--
-- Why READ_COMMITTED_SNAPSHOT OFF?
--   SQL Server has two ways to implement READ COMMITTED:
--     (a) locking:       a reader waits when a writer holds a lock on the row (the classic behaviour).
--     (b) row versioning: a reader gets the last committed copy of the row and never waits (RCSI).
--   Docker/on-prem SQL Server uses (a) by default. Azure SQL Database uses (b) by default.
--   We switch it OFF explicitly so the lab starts with the textbook behaviour, then 06-rcsi.sql
--   07-rcsi-azure-behaviour.sql turns it ON to show the Azure behaviour on the same data.

IF DB_ID(N'IsoLab') IS NOT NULL
BEGIN
    ALTER DATABASE IsoLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE IsoLab;
END;
GO

CREATE DATABASE IsoLab;
GO

ALTER DATABASE IsoLab SET READ_COMMITTED_SNAPSHOT OFF WITH ROLLBACK IMMEDIATE;
GO

SELECT name, is_read_committed_snapshot_on
FROM sys.databases
WHERE name = N'IsoLab';
GO
