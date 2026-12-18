-- Day 11 phase 3: runs the two statements EF Core sends (copied from the API log, parameters
-- passed the same way EF does, with sp_executesql) and prints, for each one:
--   * STATISTICS IO   -> logical reads (8 KB pages read from memory) and scans
--   * STATISTICS TIME -> CPU and elapsed time
--   * STATISTICS XML  -> the ACTUAL execution plan (what really ran, with real row counts)
-- Run with: sqlcmd -y 0 -d Quotes -i capture-plan.sql -o plan-output.txt
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
SET STATISTICS XML ON;
GO

PRINT '##### QUERY 1: list the first 50 authors (EF: SELECT DISTINCT ... ORDER BY ... TOP(@p))';
EXEC sp_executesql
    N'SELECT TOP(@p) [q0].[Author]
FROM (
    SELECT DISTINCT [q].[Author]
    FROM [Quotes] AS [q]
    WHERE [q].[IsDeleted] = CAST(0 AS bit)
) AS [q0]
ORDER BY [q0].[Author]',
    N'@p int', @p = 50;
GO

PRINT '##### QUERY 2: one author''s quotes (EF sends this 50 times per request)';
EXEC sp_executesql
    N'SELECT [q].[Id], [q].[Author], [q].[IsDeleted], [q].[OwnerId], [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[IsDeleted] = CAST(0 AS bit) AND [q].[Author] = @author',
    N'@author nvarchar(200)', @author = N'Author 0001';
GO
