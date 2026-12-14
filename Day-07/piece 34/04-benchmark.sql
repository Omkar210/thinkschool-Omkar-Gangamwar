-- Phase 3b: measure A, B, C on 200,000 rows / 5,000 authors, before and after an index.
-- Results go into temp tables (SELECT ... INTO) so STATISTICS IO measures the work, not printing.
USE JoinsLab;
GO
SET NOCOUNT ON;
DROP TABLE IF EXISTS dbo.QuotesBig;
CREATE TABLE dbo.QuotesBig
(
    Id INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_QuotesBig PRIMARY KEY,
    Author NVARCHAR(200) NOT NULL, [Text] NVARCHAR(1000) NOT NULL,
    IsDeleted BIT NOT NULL DEFAULT 0, OwnerId NVARCHAR(100) NULL
);
INSERT INTO dbo.QuotesBig (Author, [Text], IsDeleted)
SELECT TOP (200000)
    CONCAT(N'Author ', n % 5000), CONCAT(N'Quote number ', n), CASE WHEN n % 10 = 0 THEN 1 ELSE 0 END
FROM (SELECT ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS n
      FROM sys.all_objects a CROSS JOIN sys.all_objects b) AS numbers;
GO
CREATE OR ALTER PROCEDURE dbo.RunAll AS
BEGIN
    SET NOCOUNT ON;
    DROP TABLE IF EXISTS #A, #B, #C;
    PRINT '=== A: CTE + window functions';
    SET STATISTICS IO, TIME ON;
    WITH R AS (SELECT Id, Author, [Text], COUNT(*) OVER (PARTITION BY Author) AS QuoteCount,
                      ROW_NUMBER() OVER (PARTITION BY Author ORDER BY Id DESC) AS RecencyRank
               FROM dbo.QuotesBig WHERE IsDeleted = 0)
    SELECT Author, QuoteCount, Id AS LatestQuoteId, [Text] AS LatestQuoteText INTO #A FROM R WHERE RecencyRank = 1;
    SET STATISTICS IO, TIME OFF;
    PRINT '=== B: CTE + INNER JOIN';
    SET STATISTICS IO, TIME ON;
    WITH S AS (SELECT Author, COUNT(*) AS QuoteCount, MAX(Id) AS LatestQuoteId FROM dbo.QuotesBig WHERE IsDeleted = 0 GROUP BY Author)
    SELECT s.Author, s.QuoteCount, s.LatestQuoteId, q.[Text] AS LatestQuoteText INTO #B
    FROM S s INNER JOIN dbo.QuotesBig q ON q.Id = s.LatestQuoteId;
    SET STATISTICS IO, TIME OFF;
    PRINT '=== C: correlated subqueries';
    SET STATISTICS IO, TIME ON;
    SELECT a.Author,
      (SELECT COUNT(*) FROM dbo.QuotesBig q WHERE q.Author = a.Author AND q.IsDeleted = 0) AS QuoteCount,
      (SELECT TOP (1) q.Id FROM dbo.QuotesBig q WHERE q.Author = a.Author AND q.IsDeleted = 0 ORDER BY q.Id DESC) AS LatestQuoteId,
      (SELECT TOP (1) q.[Text] FROM dbo.QuotesBig q WHERE q.Author = a.Author AND q.IsDeleted = 0 ORDER BY q.Id DESC) AS LatestQuoteText
    INTO #C FROM (SELECT DISTINCT Author FROM dbo.QuotesBig WHERE IsDeleted = 0) a;
    SET STATISTICS IO, TIME OFF;
    SELECT (SELECT COUNT(*) FROM #A) AS RowsA, (SELECT COUNT(*) FROM #B) AS RowsB, (SELECT COUNT(*) FROM #C) AS RowsC,
           (SELECT COUNT(*) FROM (SELECT * FROM #A EXCEPT SELECT * FROM #B) x) AS DiffAB,
           (SELECT COUNT(*) FROM (SELECT * FROM #A EXCEPT SELECT * FROM #C) y) AS DiffAC;
END
GO
PRINT '########## NO INDEX (what the real schema has: only the Id primary key)';
EXEC dbo.RunAll;
GO
CREATE INDEX IX_QuotesBig_Author_Id ON dbo.QuotesBig (Author, Id) INCLUDE (IsDeleted);
GO
PRINT '########## WITH INDEX (Author, Id) INCLUDE (IsDeleted)';
EXEC dbo.RunAll;
GO
