-- Phase 1: scratch database shaped like the real tables (QuotesDbContext.cs / InitialSqlServer migration).
-- Safe to re-run: drops and recreates WindowLab.
USE master;
GO
IF DB_ID(N'WindowLab') IS NOT NULL
BEGIN
    ALTER DATABASE WindowLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE WindowLab;
END
GO
CREATE DATABASE WindowLab;
GO
USE WindowLab;
GO

CREATE TABLE dbo.Quotes
(
    Id        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Quotes PRIMARY KEY,
    Author    NVARCHAR(200)     NOT NULL,
    [Text]    NVARCHAR(1000)    NOT NULL,
    IsDeleted BIT               NOT NULL CONSTRAINT DF_Quotes_IsDeleted DEFAULT 0,
    OwnerId   NVARCHAR(100)     NULL,
    -- NOT in the real table (it has only the identity Id). Added in this lab so quotes have a date
    -- for the LAG exercise in 04-quote-gaps.sql. The real database would need an EF Core migration
    -- for it, and old rows would have no true date to back-fill.
    CreatedAtUtc DATETIME2      NOT NULL
);

CREATE TABLE dbo.Collections
(
    Id      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Collections PRIMARY KEY,
    Name    NVARCHAR(80)      NOT NULL,
    OwnerId NVARCHAR(100)     NOT NULL,
    Version INT               NOT NULL CONSTRAINT DF_Collections_Version DEFAULT 0
);

-- AddedAt is the only real timestamp in the schema, so LAG/LEAD and the running total use it.
CREATE TABLE dbo.CollectionItems
(
    Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CollectionItems PRIMARY KEY,
    CollectionId INT               NOT NULL CONSTRAINT FK_CollectionItems_Collections REFERENCES dbo.Collections (Id) ON DELETE CASCADE,
    QuoteId      INT               NOT NULL,
    AddedAt      DATETIME2         NOT NULL,
    CONSTRAINT UQ_CollectionItems_Collection_Quote UNIQUE (CollectionId, QuoteId)
);
GO

-- Same quotes as piece 34. Counts of VISIBLE quotes: Marcus 3, Seneca 3 (a TIE), Lao Tzu 2, Ada 1,
-- Epictetus 0 (both deleted).
--
-- CreatedAtUtc traps for 04-quote-gaps.sql (dates need not follow Id order: think bulk import):
--   Marcus (Ids 1,5,9,12): Id 12 is deleted AND dated between Id 5 and Id 9, so the visible gap
--                          5 -> 9 must be 7 days, not the 4 days a deleted "previous" would give.
--   Lao Tzu (Ids 3,10)   : the SAME instant -> a tie that needs Id as tie-breaker, gap 0.
--   Seneca (Ids 7,11)    : 23:50 then 00:10 the next day -> 1 calendar day but only 0.01 elapsed.
--   Ada (Id 6)           : one quote -> gap NULL.   Epictetus (Ids 4,8): deleted -> absent.
INSERT INTO dbo.Quotes (Author, [Text], IsDeleted, OwnerId, CreatedAtUtc) VALUES
 (N'Marcus Aurelius', N'You have power over your mind, not outside events.',        0, N'local:1', '2026-11-01T08:00:00'),
 (N'Seneca',          N'We suffer more often in imagination than in reality.',      0, N'local:1', '2026-11-02T09:00:00'),
 (N'Lao Tzu',         N'A journey of a thousand miles begins with a single step.',  0, N'local:2', '2026-11-03T12:00:00'),
 (N'Epictetus',       N'It is not what happens to you, but how you react.',         1, N'local:2', '2026-11-03T15:00:00'),
 (N'Marcus Aurelius', N'The impediment to action advances action.',                 0, N'local:1', '2026-11-04T08:00:00'),
 (N'Ada Lovelace',    N'That brain of mine is something more than merely mortal.',  0, N'local:3', '2026-11-05T15:30:00'),
 (N'Seneca',          N'Luck is what happens when preparation meets opportunity.',  0, N'local:1', '2026-11-06T23:50:00'),
 (N'Epictetus',       N'First say to yourself what you would be.',                  1, N'local:2', '2026-11-06T23:55:00'),
 (N'Marcus Aurelius', N'Waste no more time arguing what a good man should be.',     0, N'local:1', '2026-11-11T08:00:00'),
 (N'Lao Tzu',         N'Knowing others is wisdom; knowing yourself is enlightenment.', 0, N'local:2', '2026-11-03T12:00:00'),
 (N'Seneca',          N'Difficulties strengthen the mind, as labor does the body.', 0, N'local:1', '2026-11-07T00:10:00'),
 (N'Marcus Aurelius', N'Very little is needed to make a happy life.',               1, N'local:1', '2026-11-08T08:00:00');

INSERT INTO dbo.Collections (Name, OwnerId) VALUES
 (N'Stoic favourites', N'local:1'),   -- Id 1
 (N'Reading list',     N'local:2');   -- Id 2

-- Built to expose window-function behaviour:
--   Collection 1: two items at the EXACT same instant (quotes 1 and 2) -> ties in ORDER BY, and a
--                 3-day then 4-day gap -> LAG/LEAD show real gaps.
--   Collection 2: two items tied again (quotes 6 and 10) at the end -> running total, default frame.
INSERT INTO dbo.CollectionItems (CollectionId, QuoteId, AddedAt) VALUES
 (1, 1,  '2026-12-01T09:00:00'),
 (1, 2,  '2026-12-01T09:00:00'),   -- tie with the row above
 (1, 5,  '2026-12-03T10:30:00'),
 (1, 7,  '2026-12-07T08:15:00'),
 (1, 9,  '2026-12-07T18:00:00'),
 (2, 3,  '2026-12-02T12:00:00'),
 (2, 6,  '2026-12-04T12:00:00'),
 (2, 10, '2026-12-04T12:00:00');   -- tie with the row above
GO

SELECT (SELECT COUNT(*) FROM dbo.Quotes)          AS Quotes,
       (SELECT COUNT(*) FROM dbo.Collections)     AS Collections,
       (SELECT COUNT(*) FROM dbo.CollectionItems) AS CollectionItems;
GO
