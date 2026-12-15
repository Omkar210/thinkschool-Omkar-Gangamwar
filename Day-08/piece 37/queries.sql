-- The three queries measured after every step. Run with sqlcmd and pass the variable plan:
--   -v plan=OFF   logical reads (SET STATISTICS IO)
--   -v plan=ON    also returns the ACTUAL execution plan as XML (SET STATISTICS XML)
-- OPTION (MAXDOP 1) keeps the plans single-threaded, so reads and plan shapes are easy to compare.
USE IndexLab;
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS XML $(plan);

PRINT '### Q1 point lookup by Id';
SELECT Id, Author, [Text], IsDeleted, OwnerId, CreatedAtUtc
FROM dbo.QuotesIdx
WHERE Id = 77777
OPTION (MAXDOP 1);

PRINT '### Q2 rare author, needs every column (Text too)';
SELECT Id, Author, [Text], IsDeleted, OwnerId, CreatedAtUtc
FROM dbo.QuotesIdx
WHERE Author = N'Author 0042'
OPTION (MAXDOP 1);

PRINT '### Q2b rare author, needs only Id, Author, CreatedAtUtc (can be covered)';
SELECT Id, Author, CreatedAtUtc
FROM dbo.QuotesIdx
WHERE Author = N'Author 0042'
OPTION (MAXDOP 1);

PRINT '### Q3 latest 20 quotes of one owner';
SELECT TOP (20) Id, [Text], CreatedAtUtc
FROM dbo.QuotesIdx
WHERE OwnerId = N'local:123' AND IsDeleted = 0
ORDER BY CreatedAtUtc DESC
OPTION (MAXDOP 1);

PRINT '### Q4 hot author (20,000 of 100,000 rows)';
SELECT Id, Author, CreatedAtUtc
FROM dbo.QuotesIdx
WHERE Author = N'Marcus Aurelius'
OPTION (MAXDOP 1);
