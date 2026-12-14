-- Phase 1: scratch database for the set-operations exercise. Safe to re-run: drops and recreates SetLab.
--
-- REAL tables (same shape as QuotesDbContext.cs): Quotes, Collections, CollectionItems.
-- LAB-ONLY tables: Tags and QuoteTags. The real database has no tags or categories; making
-- them real would need entities, an EF Core migration, endpoints and tests. They exist here only
-- so the exercise has something to run on.
USE master;
GO
IF DB_ID(N'SetLab') IS NOT NULL
BEGIN
    ALTER DATABASE SetLab SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE SetLab;
END
GO
CREATE DATABASE SetLab;
GO
USE SetLab;
GO

-- ---- real tables ---------------------------------------------------------------------------
CREATE TABLE dbo.Quotes
(
    Id        INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Quotes PRIMARY KEY,
    Author    NVARCHAR(200)     NOT NULL,
    [Text]    NVARCHAR(1000)    NOT NULL,
    IsDeleted BIT               NOT NULL CONSTRAINT DF_Quotes_IsDeleted DEFAULT 0,
    OwnerId   NVARCHAR(100)     NULL
);

CREATE TABLE dbo.Collections
(
    Id      INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Collections PRIMARY KEY,
    Name    NVARCHAR(80)      NOT NULL,
    OwnerId NVARCHAR(100)     NOT NULL,
    Version INT               NOT NULL CONSTRAINT DF_Collections_Version DEFAULT 0
);

CREATE TABLE dbo.CollectionItems
(
    Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_CollectionItems PRIMARY KEY,
    CollectionId INT               NOT NULL CONSTRAINT FK_CollectionItems_Collections REFERENCES dbo.Collections (Id) ON DELETE CASCADE,
    QuoteId      INT               NOT NULL,
    AddedAt      DATETIME2         NOT NULL,
    CONSTRAINT UQ_CollectionItems_Collection_Quote UNIQUE (CollectionId, QuoteId)
);

-- ---- lab-only tables -----------------------------------------------------------------------
-- The same tag NAME can exist in two categories ("resilience" in philosophy AND self-help), so a
-- combined tag list has real duplicates to remove.
CREATE TABLE dbo.Tags
(
    Id       INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Tags PRIMARY KEY,
    Name     NVARCHAR(50)      NOT NULL,
    Category NVARCHAR(50)      NOT NULL,
    CONSTRAINT UQ_Tags_Category_Name UNIQUE (Category, Name)
);

CREATE TABLE dbo.QuoteTags
(
    QuoteId INT NOT NULL CONSTRAINT FK_QuoteTags_Quotes REFERENCES dbo.Quotes (Id),
    TagId   INT NOT NULL CONSTRAINT FK_QuoteTags_Tags   REFERENCES dbo.Tags (Id),
    CONSTRAINT PK_QuoteTags PRIMARY KEY (QuoteId, TagId)
);
GO

-- ---- seed ----------------------------------------------------------------------------------
-- Visible authors: Marcus, Seneca, Lao Tzu, Ada, Plato, Brene, Maya. Epictetus has ONLY a deleted quote.
INSERT INTO dbo.Quotes (Author, [Text], IsDeleted, OwnerId) VALUES
 (N'Marcus Aurelius', N'You have power over your mind, not outside events.',            0, N'local:1'), -- 1
 (N'Marcus Aurelius', N'The impediment to action advances action.',                     0, N'local:1'), -- 2
 (N'Seneca',          N'We suffer more often in imagination than in reality.',          0, N'local:1'), -- 3
 (N'Seneca',          N'Luck is what happens when preparation meets opportunity.',      0, N'local:1'), -- 4
 (N'Lao Tzu',         N'A journey of a thousand miles begins with a single step.',      0, N'local:2'), -- 5
 (N'Epictetus',       N'It is not what happens to you, but how you react.',             1, N'local:2'), -- 6 (deleted)
 (N'Ada Lovelace',    N'That brain of mine is something more than merely mortal.',      0, N'local:3'), -- 7
 (N'Plato',           N'The beginning is the most important part of the work.',         0, N'local:4'), -- 8
 (N'Brene Brown',     N'Courage starts with showing up and letting ourselves be seen.', 0, N'local:5'), -- 9
 (N'Maya Angelou',    N'You may encounter many defeats, but you must not be defeated.', 0, N'local:5'), -- 10
 (N'Maya Angelou',    N'Do the best you can until you know better.',                    0, N'local:5'), -- 11
 (N'Lao Tzu',         N'Knowing others is wisdom; knowing yourself is enlightenment.',  0, N'local:2'); -- 12

-- Tag ids: 1 stoicism, 2 resilience(philosophy), 3 wisdom | 4 resilience(self-help), 5 courage, 6 habits | 7 science
-- "habits" has no quotes; "science" is a THIRD category that the combined list must NOT include.
INSERT INTO dbo.Tags (Name, Category) VALUES
 (N'stoicism',   N'philosophy'),
 (N'resilience', N'philosophy'),
 (N'wisdom',     N'philosophy'),
 (N'resilience', N'self-help'),
 (N'courage',    N'self-help'),
 (N'habits',     N'self-help'),
 (N'curiosity',  N'science');

-- Tagged quotes. Marcus: quote 1 tagged, quote 2 not -> Marcus HAS tags (author-level question).
-- Maya: quote 10 tagged, quote 11 not -> same. Ada and Plato: nothing tagged -> the answer to question 1.
-- Epictetus's DELETED quote 6 is tagged -> must not drag Epictetus into any result.
INSERT INTO dbo.QuoteTags (QuoteId, TagId) VALUES
 (1, 1), (3, 2), (3, 3), (5, 3), (9, 5), (10, 4), (6, 1);

INSERT INTO dbo.Collections (Name, OwnerId) VALUES
 (N'classic', N'local:1'),  -- Id 1
 (N'modern',  N'local:5');  -- Id 2

-- classic: Marcus(1), Seneca(3), Lao Tzu(5), Plato(8), Epictetus(6, deleted)
-- modern : Seneca(4), Ada(7), Brene(9), Maya(10), Lao Tzu(12), Epictetus(6, deleted)
-- In both sets: Seneca and Lao Tzu. Epictetus is in both only through a DELETED quote.
INSERT INTO dbo.CollectionItems (CollectionId, QuoteId, AddedAt) VALUES
 (1, 1, '2026-12-01T09:00:00'), (1, 3, '2026-12-01T09:05:00'), (1, 5, '2026-12-01T09:10:00'),
 (1, 8, '2026-12-01T09:15:00'), (1, 6, '2026-12-01T09:20:00'),
 (2, 4, '2026-12-02T10:00:00'), (2, 7, '2026-12-02T10:05:00'), (2, 9, '2026-12-02T10:10:00'),
 (2, 10, '2026-12-02T10:15:00'), (2, 12, '2026-12-02T10:20:00'), (2, 6, '2026-12-02T10:25:00');
GO

SELECT (SELECT COUNT(*) FROM dbo.Quotes)          AS Quotes,
       (SELECT COUNT(*) FROM dbo.Tags)            AS Tags,
       (SELECT COUNT(*) FROM dbo.QuoteTags)       AS QuoteTags,
       (SELECT COUNT(*) FROM dbo.Collections)     AS Collections,
       (SELECT COUNT(*) FROM dbo.CollectionItems) AS CollectionItems;
GO
