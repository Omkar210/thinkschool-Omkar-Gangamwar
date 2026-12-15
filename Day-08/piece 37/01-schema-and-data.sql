-- Phase 1: a 100,000-row lab table shaped like the real Quotes table, created as a HEAP
-- (no primary key, no index of any kind) so every index added later has a visible before/after.
-- Safe to re-run: drops and recreates IndexLab.
--
-- Lab-only: CreatedAtUtc. The real Quotes table has no date column; it is here so the
-- "latest N quotes of an owner" query has something to sort by.
USE master;
GO
IF DB_ID(N'IndexLab') IS NOT NULL
BEGIN
    ALTER DATABASE IndexLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE IndexLab;
END
GO
CREATE DATABASE IndexLab;
GO
USE IndexLab;
GO

CREATE TABLE dbo.QuotesIdx
(
    Id           INT IDENTITY(1,1) NOT NULL,      -- NOT a primary key yet: the table is a heap
    Author       NVARCHAR(200)     NOT NULL,
    [Text]       NVARCHAR(1000)    NOT NULL,
    IsDeleted    BIT               NOT NULL,
    OwnerId      NVARCHAR(100)     NULL,
    CreatedAtUtc DATETIME2         NOT NULL
);
GO

-- Generated data, shaped on purpose:
--   Author : 20% of all rows (every 5th) belong to ONE hot author, 'Marcus Aurelius' (20,000 rows).
--            The other 80,000 rows spread over ~1,600 authors ('Author 0001'.. 'Author 1999', minus the
--            numbers divisible by 5, which the hot-author rule above takes), ~50 rows each.
--            -> a rare author to seek, and a hot author where an index stops paying off.
--   OwnerId: 500 owners ('local:0'..'local:499'), ~200 rows each.
--   IsDeleted: 5% of rows (every 20th).
--   CreatedAtUtc: one row every 5 minutes starting 2025-01-01, so dates increase with Id.
--   Text   : ~120 characters, so rows are wide enough that the table spans thousands of pages.
-- (ROW_NUMBER over a cross join of system views is a quick way to make a numbers table.)
INSERT INTO dbo.QuotesIdx (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc)
SELECT TOP (100000)
    CASE WHEN n % 5 = 0 THEN N'Marcus Aurelius'
         ELSE CONCAT(N'Author ', RIGHT(CONCAT(N'0000', n % 2000), 4)) END,
    CONCAT(N'Quote number ', n, N' ', REPLICATE(N'lorem ipsum ', 9)),
    CASE WHEN n % 20 = 0 THEN 1 ELSE 0 END,
    CONCAT(N'local:', n % 500),
    DATEADD(MINUTE, n * 5, '2025-01-01')
FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
      FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b) AS numbers
ORDER BY n;
GO

-- What we built: row counts, and how many 8 KB pages the table takes (index_id 0 = heap).
SELECT COUNT(*) AS TotalRows,
       COUNT(DISTINCT Author)  AS Authors,
       COUNT(DISTINCT OwnerId) AS Owners,
       SUM(CASE WHEN Author = N'Marcus Aurelius' THEN 1 ELSE 0 END) AS HotAuthorRows
FROM dbo.QuotesIdx;

SELECT i.name AS IndexName, i.type_desc AS IndexType, ps.used_page_count AS Pages,
       CAST(ps.used_page_count * 8 / 1024.0 AS DECIMAL(9,2)) AS SizeMB
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i ON i.object_id = ps.object_id AND i.index_id = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.QuotesIdx');
GO
