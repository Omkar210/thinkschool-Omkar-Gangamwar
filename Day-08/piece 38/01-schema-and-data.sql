-- Phase 1: scratch database for the covering-index exercise. Safe to re-run: drops and recreates CoverLab.
-- Separate from piece 37's IndexLab: this piece starts from a table that ALREADY has a clustered
-- primary key (like your real Quotes table) and ONE plain non-clustered index on Author.
--
-- Lab-only: CreatedAtUtc. The real Quotes table has no date column.
USE master;
GO
IF DB_ID(N'CoverLab') IS NOT NULL
BEGIN
    ALTER DATABASE CoverLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE CoverLab;
END
GO
CREATE DATABASE CoverLab;
GO
USE CoverLab;
GO

-- Lets SQL Server keep the LAST ACTUAL plan of each query (SQL Server 2019+), so the plan can be read
-- back with plain SQL (sys.dm_exec_query_plan_stats) instead of copying XML around.
ALTER DATABASE SCOPED CONFIGURATION SET LAST_QUERY_PLAN_STATS = ON;
GO

CREATE TABLE dbo.QuotesCov
(
    Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotesCov PRIMARY KEY CLUSTERED,
    Author       NVARCHAR(200)     NOT NULL,
    [Text]       NVARCHAR(1000)    NOT NULL,
    IsDeleted    BIT               NOT NULL,
    OwnerId      NVARCHAR(100)     NULL,
    CreatedAtUtc DATETIME2         NOT NULL
);
GO

-- 100,000 generated rows: 2,000 authors ('Author 0000'..'Author 1999'), exactly 50 rows each;
-- 500 owners; 5% deleted (every 20th row); one row every 5 minutes; ~120-character Text.
-- (ROW_NUMBER over a cross join of system views is a quick way to make a numbers table.)
INSERT INTO dbo.QuotesCov (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc)
SELECT TOP (100000)
    CONCAT(N'Author ', RIGHT(CONCAT(N'0000', n % 2000), 4)),
    CONCAT(N'Quote number ', n, N' ', REPLICATE(N'lorem ipsum ', 9)),
    CASE WHEN n % 20 = 0 THEN 1 ELSE 0 END,
    CONCAT(N'local:', n % 500),
    DATEADD(MINUTE, n * 5, '2025-01-01')
FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
      FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers
ORDER BY n;
GO

-- The "before" state: a plain index with only the Author key. Its leaf level holds (Author, Id):
-- Id is there because it is the clustered key, the pointer back to the full row.
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author ON dbo.QuotesCov (Author);
GO

-- What we built.
SELECT COUNT(*) AS TotalRows,
       COUNT(DISTINCT Author) AS Authors,
       SUM(CASE WHEN Author = N'Author 0042' THEN 1 ELSE 0 END) AS RowsForAuthor0042
FROM dbo.QuotesCov;

SELECT i.name AS IndexName, i.type_desc AS IndexType, ps.used_page_count AS Pages
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i ON i.object_id = ps.object_id AND i.index_id = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.QuotesCov')
ORDER BY i.index_id;
GO
