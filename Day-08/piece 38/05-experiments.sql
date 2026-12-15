-- Phase 2c: where covering fails or costs. Needs 03 and 04 to have run first (04 creates dbo.ShowPlan).
-- Starts from the full covering index and ends by restoring it, so it can be re-run.
USE CoverLab;
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
GO

-- ============================================================================
-- E1. PARTIAL INCLUDE: leave IsDeleted out. IsDeleted is in the WHERE clause, so the index still cannot
--     answer the query alone: the Key Lookup comes back (to read IsDeleted), even though no column of
--     the SELECT list is missing. A predicate column counts as "needed" just like an output column.
-- ============================================================================
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc)
WITH (DROP_EXISTING = ON);
GO
SET STATISTICS IO ON;
PRINT '--- E1: INCLUDE (OwnerId, CreatedAtUtc) only, IsDeleted missing';
DECLARE @Id INT, @OwnerId NVARCHAR(100), @CreatedAtUtc DATETIME2;
SELECT /* CoverE1_partial */ @Id = Id, @OwnerId = OwnerId, @CreatedAtUtc = CreatedAtUtc
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO
EXEC dbo.ShowPlan N'CoverE1_partial';
GO

-- ============================================================================
-- E2. FILTER ON AN INCLUDED COLUMN: included columns are stored at the leaf but NOT sorted, so they
--     cannot be used to seek. First restore the full covering index, then filter on OwnerId.
--     The index still covers the query, so SQL Server reads the whole (smaller) index instead of the table.
-- ============================================================================
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)
WITH (DROP_EXISTING = ON);
GO
SET STATISTICS IO ON;
PRINT '--- E2: WHERE OwnerId = ... (an INCLUDEd column, not a key column)';
DECLARE @Id INT, @Author NVARCHAR(200);
SELECT /* CoverE2_filter */ @Id = Id, @Author = Author
FROM dbo.QuotesCov
WHERE OwnerId = N'local:42'
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO
EXEC dbo.ShowPlan N'CoverE2_filter';
GO

-- ============================================================================
-- E3. THE COST OF COVERING A WIDE COLUMN: a query that also needs [Text] (up to 1000 characters).
--     With the index from above the Key Lookup is back. Adding [Text] to INCLUDE removes it, but the index
--     now carries a second copy of the widest column. Index pages are printed before and after.
-- ============================================================================
PRINT '--- E3a: index size BEFORE adding Text';
SELECT i.name AS IndexName, ps.used_page_count AS Pages
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i ON i.object_id = ps.object_id AND i.index_id = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.QuotesCov') AND i.name = N'IX_QuotesCov_Author';
GO
SET STATISTICS IO ON;
PRINT '--- E3a: query needs [Text], index does not include it';
DECLARE @Id INT, @Text NVARCHAR(1000);
SELECT /* CoverE3_noText */ @Id = Id, @Text = [Text]
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO
EXEC dbo.ShowPlan N'CoverE3_noText';
GO

CREATE NONCLUSTERED INDEX IX_QuotesCov_Author ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc, IsDeleted, [Text])
WITH (DROP_EXISTING = ON);
GO
PRINT '--- E3b: index size AFTER adding Text';
SELECT i.name AS IndexName, ps.used_page_count AS Pages
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i ON i.object_id = ps.object_id AND i.index_id = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.QuotesCov') AND i.name = N'IX_QuotesCov_Author';
GO
SET STATISTICS IO ON;
PRINT '--- E3b: same query, index now includes [Text]';
DECLARE @Id INT, @Text NVARCHAR(1000);
SELECT /* CoverE3_withText */ @Id = Id, @Text = [Text]
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO
EXEC dbo.ShowPlan N'CoverE3_withText';
GO

-- Restore the recommended index (no Text) so the lab ends in the state from 03-include-index.sql.
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)
WITH (DROP_EXISTING = ON);
GO
