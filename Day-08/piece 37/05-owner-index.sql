-- Phase 3a: second NON-CLUSTERED index, for "latest 20 quotes of one owner" (Q3).
-- Key = (OwnerId, CreatedAtUtc DESC): the rows of one owner are already stored newest-first,
-- so the query seeks to the owner and reads the first rows. No Sort step is needed.
-- Text and IsDeleted are NOT in the index, so the ~20 rows we keep still need a Key Lookup each.
-- (Adding Text to INCLUDE would cover the query but copy the widest column into the index.)
USE IndexLab;
GO
CREATE NONCLUSTERED INDEX IX_QuotesIdx_Owner_Created
    ON dbo.QuotesIdx (OwnerId, CreatedAtUtc DESC);
GO
