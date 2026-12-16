-- Day-09 / piece 40: reproduce and resolve a deadlock.
-- File 01 (DOCKER): create the scratch database, two tables, and one row in each.
-- Run it connected to master. (On Azure SQL Database create the database with the Azure CLI first,
-- see the README, then run only the part after the first GO.)
--
-- A deadlock needs TWO resources that two sessions want in opposite orders:
--   resource 1 = the Alice row in dbo.Accounts
--   resource 2 = the order row in dbo.Orders

IF DB_ID(N'DeadlockLab') IS NOT NULL
BEGIN
    ALTER DATABASE DeadlockLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE DeadlockLab;
END;
GO

CREATE DATABASE DeadlockLab;
GO
