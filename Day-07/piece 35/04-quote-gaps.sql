-- Exercise: per author, each visible quote with a running count and the gap in days since that
-- author's previous quote (LAG).
-- Uses Quotes.CreatedAtUtc, which exists only in this lab (see 01-schema-and-seed.sql).
USE WindowLab;
GO

SELECT
    q.Author,
    q.Id,
    q.CreatedAtUtc,

    -- Running count: 1 for the author's first quote, 2 for the second, ...
    -- COUNT(*) with ORDER BY defaults to a RANGE frame, which gives tied rows the same number.
    -- ROWS + the unique Id in ORDER BY makes it 1,2,3 every time.
    COUNT(*) OVER (PARTITION BY q.Author ORDER BY q.CreatedAtUtc, q.Id
                   ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)                AS QuoteNumber,

    -- LAG reads the previous row of the same author. The first quote has none: NULL, not an error.
    LAG(q.CreatedAtUtc) OVER (PARTITION BY q.Author ORDER BY q.CreatedAtUtc, q.Id)  AS PreviousQuoteAt,

    -- Calendar days: counts midnights crossed (23:50 -> 00:10 next day = 1).
    DATEDIFF(DAY,
             LAG(q.CreatedAtUtc) OVER (PARTITION BY q.Author ORDER BY q.CreatedAtUtc, q.Id),
             q.CreatedAtUtc)                                                        AS DaysSincePrevious,

    -- Elapsed days: real time between the two quotes, as a fraction (23:50 -> 00:10 = 0.01).
    CAST(DATEDIFF(MINUTE,
                  LAG(q.CreatedAtUtc) OVER (PARTITION BY q.Author ORDER BY q.CreatedAtUtc, q.Id),
                  q.CreatedAtUtc) / 1440.0 AS DECIMAL(9, 2))                        AS ElapsedDays
FROM dbo.Quotes AS q
-- Soft-deleted quotes are removed BEFORE the window functions run, so a deleted quote is neither
-- counted nor used as "the previous quote". (Raw SQL gets no EF Core query filter.)
WHERE q.IsDeleted = 0
ORDER BY q.Author, q.CreatedAtUtc, q.Id;
GO
