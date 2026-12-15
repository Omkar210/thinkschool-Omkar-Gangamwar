-- Phase 2b: first NON-CLUSTERED index, on Author. A separate B-tree: (Author, Id) at the leaf,
-- where Id (the clustered key) is the "row locator" that points back into the table.
-- Q2 needs [Text] and other columns the index does not hold, so every matching row costs a
-- KEY LOOKUP into the clustered index.
USE IndexLab;
GO
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Author ON dbo.QuotesIdx (Author);
GO
