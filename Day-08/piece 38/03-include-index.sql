-- Phase 2a: the covering index. The query from 02-before.sql needs, besides Author (the seek key):
--   Id            -> already at the index leaf (Id is the clustered key)
--   OwnerId       -> SELECT list
--   CreatedAtUtc  -> SELECT list
--   IsDeleted     -> WHERE predicate
-- INCLUDE stores those three columns at the index LEAF only. They are not part of the sort order, so
-- they cannot be used to seek, but the query can read them straight from the index.
-- DROP_EXISTING = ON rebuilds the same-named index in one step instead of dropping and re-creating it.
USE CoverLab;
GO
CREATE NONCLUSTERED INDEX IX_QuotesCov_Author
    ON dbo.QuotesCov (Author)
    INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)
WITH (DROP_EXISTING = ON);
GO

SELECT i.name AS IndexName, i.type_desc AS IndexType, ps.used_page_count AS Pages
FROM sys.dm_db_partition_stats AS ps
INNER JOIN sys.indexes AS i ON i.object_id = ps.object_id AND i.index_id = ps.index_id
WHERE ps.object_id = OBJECT_ID(N'dbo.QuotesCov')
ORDER BY i.index_id;
GO
