-- Phase 3: two more ways to get the same answer as 02, on the small seed table.
-- B = CTE + INNER JOIN (the "joins and CTEs" version).
-- C = correlated subqueries in the SELECT (the version the task forbids; kept only to measure it).
USE JoinsLab;
GO

-- B: the CTE does the GROUP BY. The newest quote's Id comes from MAX(Id); the INNER JOIN on the
-- primary key then fetches that one row's Text. INNER is right: every MAX(Id) is an Id that
-- exists in Quotes, so no author can lose their row.
WITH QuoteStats AS
(
    SELECT Author, COUNT(*) AS QuoteCount, MAX(Id) AS LatestQuoteId
    FROM dbo.Quotes
    WHERE IsDeleted = 0
    GROUP BY Author
)
SELECT s.Author, s.QuoteCount, s.LatestQuoteId, q.[Text] AS LatestQuoteText
FROM QuoteStats AS s
INNER JOIN dbo.Quotes AS q ON q.Id = s.LatestQuoteId
ORDER BY s.Author;
GO

-- C: DO NOT SHIP. Three subqueries, each re-run for every author (it refers to a.Author).
SELECT
    a.Author,
    (SELECT COUNT(*) FROM dbo.Quotes q WHERE q.Author = a.Author AND q.IsDeleted = 0) AS QuoteCount,
    (SELECT TOP (1) q.Id FROM dbo.Quotes q WHERE q.Author = a.Author AND q.IsDeleted = 0 ORDER BY q.Id DESC) AS LatestQuoteId,
    (SELECT TOP (1) q.[Text] FROM dbo.Quotes q WHERE q.Author = a.Author AND q.IsDeleted = 0 ORDER BY q.Id DESC) AS LatestQuoteText
FROM (SELECT DISTINCT Author FROM dbo.Quotes WHERE IsDeleted = 0) AS a
ORDER BY a.Author;
GO
