-- Phase 3: other ways to get the same answers, and where set operators behave differently.
USE SetLab;
GO

-- 1. Q1 again with NOT EXISTS. Same result as EXCEPT; DISTINCT is needed because an author with
--    several quotes would otherwise appear once per quote (EXCEPT removes duplicates by itself).
SELECT DISTINCT q.Author
FROM dbo.Quotes AS q
WHERE q.IsDeleted = 0
  AND NOT EXISTS (SELECT 1
                  FROM dbo.Quotes AS q2
                  INNER JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q2.Id
                  WHERE q2.Author = q.Author AND q2.IsDeleted = 0)
ORDER BY q.Author;
GO

-- 2. Q2 again with GROUP BY + HAVING: authors whose visible quotes touch BOTH named collections.
--    COUNT(DISTINCT ...) is the part people forget: without DISTINCT, two classic quotes would count as "both".
SELECT q.Author
FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes      AS q ON q.Id = ci.QuoteId
WHERE c.Name IN (N'classic', N'modern') AND q.IsDeleted = 0
GROUP BY q.Author
HAVING COUNT(DISTINCT c.Name) = 2
ORDER BY q.Author;
GO

-- 3. Q3 with UNION ALL: keeps duplicates, so "resilience" appears twice (6 rows, not 5).
--    UNION ALL is cheaper (no duplicate-removal step); use it only when duplicates are impossible
--    or wanted. Wrapping it in SELECT DISTINCT gives the same result as UNION.
SELECT t.Name FROM dbo.Tags AS t WHERE t.Category = N'philosophy'
UNION ALL
SELECT t.Name FROM dbo.Tags AS t WHERE t.Category = N'self-help'
ORDER BY Name;
GO

-- 4. Proof that the alternatives return the SAME rows as the set-operator versions:
--    two EXCEPTs (A minus B, B minus A) are both empty when the sets are equal.
WITH ExceptVersion AS
(
    SELECT q.Author FROM dbo.Quotes AS q WHERE q.IsDeleted = 0
    EXCEPT
    SELECT q.Author FROM dbo.Quotes AS q INNER JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id WHERE q.IsDeleted = 0
),
NotExistsVersion AS
(
    SELECT DISTINCT q.Author FROM dbo.Quotes AS q
    WHERE q.IsDeleted = 0
      AND NOT EXISTS (SELECT 1 FROM dbo.Quotes AS q2 INNER JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q2.Id
                      WHERE q2.Author = q.Author AND q2.IsDeleted = 0)
)
SELECT
    (SELECT COUNT(*) FROM (SELECT Author FROM ExceptVersion EXCEPT SELECT Author FROM NotExistsVersion) x) AS OnlyInExcept,
    (SELECT COUNT(*) FROM (SELECT Author FROM NotExistsVersion EXCEPT SELECT Author FROM ExceptVersion) y) AS OnlyInNotExists;
GO

-- 5. NULL TRAP: EXCEPT/INTERSECT/UNION treat two NULLs as EQUAL; "= NULL" and NOT IN do not.
--    Set A = {1,2,3}. Set B = {2, NULL}. "A but not B" should be {1,3}.
SELECT 'EXCEPT' AS Method, x FROM (VALUES (1),(2),(3)) AS a(x)
EXCEPT
SELECT 'EXCEPT', y FROM (VALUES (2),(NULL)) AS b(y);          -- 1 and 3: correct

SELECT 'NOT EXISTS' AS Method, a.x
FROM (VALUES (1),(2),(3)) AS a(x)
WHERE NOT EXISTS (SELECT 1 FROM (VALUES (2),(NULL)) AS b(y) WHERE b.y = a.x);   -- 1 and 3: correct

SELECT 'NOT IN' AS Method, a.x
FROM (VALUES (1),(2),(3)) AS a(x)
WHERE a.x NOT IN (SELECT y FROM (VALUES (2),(NULL)) AS b(y));                   -- NO ROWS: wrong!
-- NOT IN means "<> 2 AND <> NULL", and <> NULL is unknown, so every row is rejected.
GO

-- 6. NULL = NULL inside a set operator: the two NULL rows are "the same row", so EXCEPT removes it.
SELECT COUNT(*) AS NullRowsLeftAfterExcept
FROM (SELECT CAST(NULL AS INT) AS v EXCEPT SELECT CAST(NULL AS INT)) AS r;      -- 0
GO

-- 7. COLUMN ORDER TRAP: columns are matched by POSITION, never by name.
BEGIN TRY
    SELECT 'a' AS Author, 1 AS Id
    INTERSECT
    SELECT 1 AS Id, 'a' AS Author;
END TRY
BEGIN CATCH
    PRINT 'Error: ' + ERROR_MESSAGE();
END CATCH;
GO
