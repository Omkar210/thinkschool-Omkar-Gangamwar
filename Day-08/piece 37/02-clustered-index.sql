-- Phase 2a: the CLUSTERED index. The table itself becomes a B-tree sorted by Id.
-- A PRIMARY KEY is clustered by default in SQL Server (that is what EF Core's Id key creates),
-- so this is the index your real Quotes table already has. A table can have only ONE,
-- because the rows themselves can only be stored in one order.
USE IndexLab;
GO
ALTER TABLE dbo.QuotesIdx ADD CONSTRAINT PK_QuotesIdx PRIMARY KEY CLUSTERED (Id);
GO
