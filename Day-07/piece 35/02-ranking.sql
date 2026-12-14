-- Phase 2: ROW_NUMBER, RANK, DENSE_RANK.
USE WindowLab;
GO

-- 1. ROW_NUMBER: a unique 1,2,3... per partition. Never ties, never skips.
--    "Top 2 newest visible quotes per author". The rank is computed in a CTE because WHERE
--    cannot see a window function from its own SELECT (WHERE runs before SELECT).
WITH Numbered AS
(
    SELECT Author, Id, [Text],
           ROW_NUMBER() OVER (PARTITION BY Author ORDER BY Id DESC) AS NewestFirst
    FROM dbo.Quotes
    WHERE IsDeleted = 0
)
SELECT Author, Id, NewestFirst
FROM Numbered
WHERE NewestFirst <= 2
ORDER BY Author, NewestFirst;
GO

-- 2. The three ranking functions side by side, on authors ordered by visible quote count.
--    Marcus and Seneca tie at 3 quotes. Watch what each function does with the tie.
--    GROUP BY runs first, so the window functions see one row per author (window functions
--    run after GROUP BY and can use its aggregates).
SELECT
    Author,
    COUNT(*) AS QuoteCount,
    ROW_NUMBER() OVER (ORDER BY COUNT(*) DESC, Author) AS RowNum,   -- Author = tie-breaker, else the tie order is arbitrary
    RANK()       OVER (ORDER BY COUNT(*) DESC)         AS Rnk,      -- ties share a rank, next rank SKIPS (1,1,3)
    DENSE_RANK() OVER (ORDER BY COUNT(*) DESC)         AS DenseRnk  -- ties share a rank, next rank does NOT skip (1,1,2)
FROM dbo.Quotes
WHERE IsDeleted = 0
GROUP BY Author
ORDER BY RowNum;
GO

-- 3. Same ranking but keeping authors with zero visible quotes (Epictetus), via LEFT JOIN.
--    The IsDeleted test is in the ON clause on purpose; in WHERE it would delete the zero rows.
--    COUNT(q.Id) counts non-NULLs, so a zero-quote author is 0, not 1.
WITH AllAuthors AS (SELECT DISTINCT Author FROM dbo.Quotes)
SELECT
    a.Author,
    COUNT(q.Id) AS QuoteCount,
    RANK()       OVER (ORDER BY COUNT(q.Id) DESC) AS Rnk,
    DENSE_RANK() OVER (ORDER BY COUNT(q.Id) DESC) AS DenseRnk
FROM AllAuthors AS a
LEFT JOIN dbo.Quotes AS q ON q.Author = a.Author AND q.IsDeleted = 0
GROUP BY a.Author
ORDER BY Rnk, a.Author;
GO

-- 4. Why "latest per author" needs ROW_NUMBER, not RANK: on ties RANK returns several rows.
--    Here the sort column is OwnerId (not unique: all of Seneca's quotes share one owner), so every
--    row ties. RANK gives all three rank 1. ROW_NUMBER still gives 1,2,3, but WHICH row gets 1 is
--    arbitrary: SQL Server may pick any of the tied rows. Always add a unique tie-breaker (Id).
WITH T AS
(
    SELECT Author, Id, OwnerId,
           ROW_NUMBER() OVER (PARTITION BY Author ORDER BY OwnerId DESC) AS RowNum,
           RANK()       OVER (PARTITION BY Author ORDER BY OwnerId DESC) AS Rnk
    FROM dbo.Quotes
    WHERE IsDeleted = 0 AND Author = N'Seneca'
)
SELECT Author, Id, OwnerId, RowNum, Rnk FROM T ORDER BY Id;
GO
