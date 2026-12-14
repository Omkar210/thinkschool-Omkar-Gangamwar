-- Phase 1: a scratch database shaped like the real Quotes table (QuotesDbContext.cs).
-- Safe to re-run: it drops and recreates JoinsLab each time.
USE master;
GO
IF DB_ID(N'JoinsLab') IS NOT NULL
BEGIN
    ALTER DATABASE JoinsLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE JoinsLab;
END
GO
CREATE DATABASE JoinsLab;
GO
USE JoinsLab;
GO

-- Same columns, types and sizes EF Core generated for Quotes.
-- There is NO Authors table and NO created-at column: Author is plain text,
-- and "most recent" has to come from the identity Id (it only ever goes up).
CREATE TABLE dbo.Quotes
(
    Id        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Quotes PRIMARY KEY,
    Author    NVARCHAR(200)     NOT NULL,
    [Text]    NVARCHAR(1000)    NOT NULL,
    IsDeleted BIT               NOT NULL CONSTRAINT DF_Quotes_IsDeleted DEFAULT 0,
    OwnerId   NVARCHAR(100)     NULL
);
GO

-- Seed built to catch the classic mistakes. Insert order = Id order.
--   Marcus Aurelius : 4 rows, the NEWEST one is soft-deleted  -> trap: forgetting IsDeleted = 0
--   Seneca          : 3 rows, normal case
--   Ada Lovelace    : 1 row                                    -> trap: author with one quote
--   Epictetus       : 2 rows, BOTH soft-deleted                -> must vanish from the result
--   Lao Tzu         : 2 rows, newest is NOT the highest-sorted text -> trap: ordering by Text instead of Id
INSERT INTO dbo.Quotes (Author, [Text], IsDeleted, OwnerId) VALUES
 (N'Marcus Aurelius', N'You have power over your mind, not outside events.',        0, N'local:1'),
 (N'Seneca',          N'We suffer more often in imagination than in reality.',      0, N'local:1'),
 (N'Lao Tzu',         N'A journey of a thousand miles begins with a single step.',  0, N'local:2'),
 (N'Epictetus',       N'It is not what happens to you, but how you react.',         1, N'local:2'),
 (N'Marcus Aurelius', N'The impediment to action advances action.',                 0, N'local:1'),
 (N'Ada Lovelace',    N'That brain of mine is something more than merely mortal.',  0, N'local:3'),
 (N'Seneca',          N'Luck is what happens when preparation meets opportunity.',  0, N'local:1'),
 (N'Epictetus',       N'First say to yourself what you would be.',                  1, N'local:2'),
 (N'Marcus Aurelius', N'Waste no more time arguing what a good man should be.',     0, N'local:1'),
 (N'Lao Tzu',         N'Knowing others is wisdom; knowing yourself is enlightenment.', 0, N'local:2'),
 (N'Seneca',          N'Difficulties strengthen the mind, as labor does the body.', 0, N'local:1'),
 (N'Marcus Aurelius', N'Very little is needed to make a happy life.',               1, N'local:1');
GO

SELECT COUNT(*) AS TotalRows,
       SUM(CASE WHEN IsDeleted = 0 THEN 1 ELSE 0 END) AS VisibleRows
FROM dbo.Quotes;
GO
