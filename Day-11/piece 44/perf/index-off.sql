-- Phase 4 measurement helper: removes the index so the "no index" setups can be measured.
-- (The EF migration AddQuotesAuthorIsDeletedIndex creates it again when the API starts on a new database.)
DROP INDEX IF EXISTS IX_Quotes_Author_IsDeleted ON Quotes;
