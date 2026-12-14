-- Phase 2: each author with their quote count and their most-recent quote, in ONE statement,
-- using a CTE (no correlated subquery in the SELECT).
USE JoinsLab;
GO

WITH RankedQuotes AS
(
    SELECT
        q.Id,
        q.Author,
        q.[Text],
        -- Quotes per author, repeated on every row of that author. Does NOT collapse rows
        -- (unlike GROUP BY), so we keep each quote's own columns next to the count.
        COUNT(*) OVER (PARTITION BY q.Author) AS QuoteCount,
        -- 1 = newest. Id is the recency proxy (no created-at column exists).
        ROW_NUMBER() OVER (PARTITION BY q.Author ORDER BY q.Id DESC) AS RecencyRank
    FROM dbo.Quotes AS q
    -- Raw SQL gets no EF Core query filter: soft-deleted rows must be removed by hand,
    -- and BEFORE the window functions run, so deleted rows are neither counted nor ranked.
    WHERE q.IsDeleted = 0
)
SELECT
    Author,
    QuoteCount,
    Id     AS LatestQuoteId,
    [Text] AS LatestQuoteText
FROM RankedQuotes
WHERE RecencyRank = 1
ORDER BY Author;
GO
