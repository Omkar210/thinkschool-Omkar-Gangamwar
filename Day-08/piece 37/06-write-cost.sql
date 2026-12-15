-- Phase 3b: the write-side cost. Insert 20,000 rows three times for each index set-up, then ROLLBACK
-- so the table is unchanged for the next run. Measured per run:
--   Ms    = time the INSERT took (rollback time not included)
--   LogKB = transaction log written by the INSERT (read before the rollback). Every index
--           entry is logged too, so this is a stable measure of the work, unlike time.
-- Ends with all three indexes in place (clustered + Author + Owner_Created).
USE IndexLab;
SET NOCOUNT ON;
IF OBJECT_ID(N'tempdb..#WriteCost') IS NOT NULL DROP TABLE #WriteCost;
CREATE TABLE #WriteCost (Config VARCHAR(40), Run INT, Ms INT, LogKB BIGINT);
GO

-- Set-up A: clustered index only
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_QuotesIdx_Owner_Created') DROP INDEX IX_QuotesIdx_Owner_Created ON dbo.QuotesIdx;
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_QuotesIdx_Author')        DROP INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx;
GO
DECLARE @run INT = 1, @t0 DATETIME2, @ms INT, @log BIGINT;
WHILE @run <= 3
BEGIN
    BEGIN TRAN;
    SET @t0 = SYSDATETIME();
    INSERT INTO dbo.QuotesIdx (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc)
    SELECT TOP (20000)
        CASE WHEN n % 5 = 0 THEN N'Marcus Aurelius' ELSE CONCAT(N'Author ', RIGHT(CONCAT(N'0000', n % 2000), 4)) END,
        CONCAT(N'Quote number ', n, N' ', REPLICATE(N'lorem ipsum ', 9)),
        CASE WHEN n % 20 = 0 THEN 1 ELSE 0 END, CONCAT(N'local:', n % 500), DATEADD(MINUTE, n * 5, '2026-01-01')
    FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers
    ORDER BY n;
    SET @ms = DATEDIFF(MILLISECOND, @t0, SYSDATETIME());
    SELECT @log = database_transaction_log_bytes_used FROM sys.dm_tran_database_transactions
    WHERE transaction_id = (SELECT transaction_id FROM sys.dm_tran_current_transaction) AND database_id = DB_ID();
    ROLLBACK;
    INSERT #WriteCost VALUES ('A: clustered only', @run, @ms, @log / 1024);
    SET @run += 1;
END
GO

-- Set-up B: clustered + IX_Author (covering, as left by phase 2)
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx (Author) INCLUDE (CreatedAtUtc);
GO
DECLARE @run INT = 1, @t0 DATETIME2, @ms INT, @log BIGINT;
WHILE @run <= 3
BEGIN
    BEGIN TRAN;
    SET @t0 = SYSDATETIME();
    INSERT INTO dbo.QuotesIdx (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc)
    SELECT TOP (20000)
        CASE WHEN n % 5 = 0 THEN N'Marcus Aurelius' ELSE CONCAT(N'Author ', RIGHT(CONCAT(N'0000', n % 2000), 4)) END,
        CONCAT(N'Quote number ', n, N' ', REPLICATE(N'lorem ipsum ', 9)),
        CASE WHEN n % 20 = 0 THEN 1 ELSE 0 END, CONCAT(N'local:', n % 500), DATEADD(MINUTE, n * 5, '2026-01-01')
    FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers
    ORDER BY n;
    SET @ms = DATEDIFF(MILLISECOND, @t0, SYSDATETIME());
    SELECT @log = database_transaction_log_bytes_used FROM sys.dm_tran_database_transactions
    WHERE transaction_id = (SELECT transaction_id FROM sys.dm_tran_current_transaction) AND database_id = DB_ID();
    ROLLBACK;
    INSERT #WriteCost VALUES ('B: + Author index', @run, @ms, @log / 1024);
    SET @run += 1;
END
GO

-- Set-up C: clustered + IX_Author + IX_Owner_Created
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Owner_Created ON dbo.QuotesIdx (OwnerId, CreatedAtUtc DESC);
GO
DECLARE @run INT = 1, @t0 DATETIME2, @ms INT, @log BIGINT;
WHILE @run <= 3
BEGIN
    BEGIN TRAN;
    SET @t0 = SYSDATETIME();
    INSERT INTO dbo.QuotesIdx (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc)
    SELECT TOP (20000)
        CASE WHEN n % 5 = 0 THEN N'Marcus Aurelius' ELSE CONCAT(N'Author ', RIGHT(CONCAT(N'0000', n % 2000), 4)) END,
        CONCAT(N'Quote number ', n, N' ', REPLICATE(N'lorem ipsum ', 9)),
        CASE WHEN n % 20 = 0 THEN 1 ELSE 0 END, CONCAT(N'local:', n % 500), DATEADD(MINUTE, n * 5, '2026-01-01')
    FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers
    ORDER BY n;
    SET @ms = DATEDIFF(MILLISECOND, @t0, SYSDATETIME());
    SELECT @log = database_transaction_log_bytes_used FROM sys.dm_tran_database_transactions
    WHERE transaction_id = (SELECT transaction_id FROM sys.dm_tran_current_transaction) AND database_id = DB_ID();
    ROLLBACK;
    INSERT #WriteCost VALUES ('C: + Author + Owner indexes', @run, @ms, @log / 1024);
    SET @run += 1;
END
GO

SELECT Config, Run, Ms, LogKB FROM #WriteCost ORDER BY Config, Run;
SELECT Config, MIN(Ms) AS BestMs, MIN(LogKB) AS LogKB FROM #WriteCost GROUP BY Config ORDER BY Config;
GO

-- A ROLLBACK removes the rows but leaves the pages they used allocated (the clustered index grew from
-- ~4,160 to ~11,500 pages), which would inflate every later scan. Rebuild to return to a clean state.
-- This is also a write-side lesson: a table that sees many inserts and deletes needs index maintenance.
ALTER INDEX ALL ON dbo.QuotesIdx REBUILD;
GO
