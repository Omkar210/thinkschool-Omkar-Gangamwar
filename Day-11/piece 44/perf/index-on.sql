-- Phase 4 measurement helper: creates the same index the EF migration creates
-- (name, columns and options identical to migration AddQuotesAuthorIsDeletedIndex).
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Quotes_Author_IsDeleted' AND object_id = OBJECT_ID('Quotes'))
    CREATE INDEX IX_Quotes_Author_IsDeleted ON Quotes (Author, IsDeleted);
