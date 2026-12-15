-- Phase 2c: make IX_QuotesIdx_Author COVER Q2b by adding CreatedAtUtc as an INCLUDEd column.
-- INCLUDE stores the column at the leaf only (not in the sort order), so the index can answer
-- the query without any Key Lookup. DROP_EXISTING = ON rebuilds the same index in place.
-- Q2 (which needs [Text]) is NOT covered and still needs lookups: covering is per-query.
USE IndexLab;
GO
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx (Author) INCLUDE (CreatedAtUtc)
WITH (DROP_EXISTING = ON);
GO
