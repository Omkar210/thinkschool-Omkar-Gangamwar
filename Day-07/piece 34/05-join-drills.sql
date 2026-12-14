-- Appendix: the join types and a recursive CTE, on the small seed table.
USE JoinsLab;
GO

-- 1. LEFT JOIN keeps rows with no match. Start from ALL authors (even fully deleted ones),
--    attach only the visible quotes. Epictetus appears with count 0.
--    Trap: the IsDeleted test must be in the ON clause. Moved to WHERE, it throws away the
--    NULL rows and the LEFT JOIN silently becomes an INNER JOIN.
WITH AllAuthors AS (SELECT DISTINCT Author FROM dbo.Quotes)
SELECT a.Author, COUNT(q.Id) AS VisibleQuotes        -- COUNT(column) skips NULLs; COUNT(*) would give 1
FROM AllAuthors AS a
LEFT JOIN dbo.Quotes AS q ON q.Author = a.Author AND q.IsDeleted = 0
GROUP BY a.Author
ORDER BY a.Author;
GO

-- 2. INNER JOIN keeps only matches. Same shape, Epictetus disappears.
WITH AllAuthors AS (SELECT DISTINCT Author FROM dbo.Quotes)
SELECT a.Author, COUNT(q.Id) AS VisibleQuotes
FROM AllAuthors AS a
INNER JOIN dbo.Quotes AS q ON q.Author = a.Author AND q.IsDeleted = 0
GROUP BY a.Author
ORDER BY a.Author;
GO

-- 3. CROSS JOIN = every row paired with every row (no ON). 5 authors x 3 owners = 15 rows.
--    Real use: build a full grid, then LEFT JOIN facts onto it so the EMPTY cells show up as 0.
WITH AllAuthors AS (SELECT DISTINCT Author FROM dbo.Quotes),
     Owners     AS (SELECT DISTINCT OwnerId FROM dbo.Quotes)
SELECT a.Author, o.OwnerId, COUNT(q.Id) AS VisibleQuotes
FROM AllAuthors AS a
CROSS JOIN Owners AS o
LEFT JOIN dbo.Quotes AS q ON q.Author = a.Author AND q.OwnerId = o.OwnerId AND q.IsDeleted = 0
GROUP BY a.Author, o.OwnerId
ORDER BY a.Author, o.OwnerId;
GO

-- 4. Recursive CTE: an anchor query, then a member that refers to the CTE itself, repeated until it
--    returns no rows. T-SQL forbids aggregates, TOP, DISTINCT and subqueries inside the recursive
--    member, so the numbering happens in a normal (non-recursive) CTE first, and the recursion
--    only walks along those numbers. Here it walks each author's visible quotes newest -> oldest.
--    Real uses: org charts, category trees, date series.
WITH Numbered AS
(
    SELECT Author, Id, ROW_NUMBER() OVER (PARTITION BY Author ORDER BY Id DESC) AS RecencyRank
    FROM dbo.Quotes
    WHERE IsDeleted = 0
),
Ladder AS
(
    -- anchor: each author's newest quote
    SELECT Author, Id, RecencyRank AS Step FROM Numbered WHERE RecencyRank = 1
    UNION ALL
    -- recursive member: the next-older quote of the same author. Stops by itself when the
    -- join finds nothing (no quote with rank Step + 1).
    SELECT n.Author, n.Id, l.Step + 1
    FROM Ladder AS l
    INNER JOIN Numbered AS n ON n.Author = l.Author AND n.RecencyRank = l.Step + 1
)
SELECT Author, MAX(Step) AS QuotesWalked
FROM Ladder
GROUP BY Author
ORDER BY Author
OPTION (MAXRECURSION 100);   -- safety net: SQL Server errors out instead of looping forever
GO
