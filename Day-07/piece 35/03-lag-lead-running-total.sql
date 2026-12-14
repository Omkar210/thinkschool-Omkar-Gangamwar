-- Phase 3: LAG / LEAD and a running total with SUM() OVER (ORDER BY ...).
USE WindowLab;
GO

-- 1. LAG looks at the previous row, LEAD at the next, inside the partition and ORDER BY.
--    The first row has no previous row, the last has no next: both give NULL (not an error).
--    Id is the tie-breaker: quotes 1 and 2 were added at the same instant.
SELECT
    ci.CollectionId,
    ci.QuoteId,
    ci.AddedAt,
    LAG(ci.AddedAt)  OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id) AS PreviousAddedAt,
    DATEDIFF(HOUR,
             LAG(ci.AddedAt) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id),
             ci.AddedAt)                                                              AS HoursSincePrevious,
    LEAD(ci.QuoteId) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id)  AS NextQuoteId
FROM dbo.CollectionItems AS ci
ORDER BY ci.CollectionId, ci.AddedAt, ci.Id;
GO

-- 2. The running-total trap. Same data, three frames. Quotes 1 and 2 (collection 1) share
--    AddedAt, and so do quotes 6 and 10 (collection 2).
--      Default frame, when ORDER BY is given and no frame:  RANGE BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW
--        RANGE treats all rows with the SAME ORDER BY value as one group, so tied rows get the same total.
--      ROWS frame: counts physical rows one by one, so every row gets its own total.
SELECT
    ci.CollectionId,
    ci.QuoteId,
    ci.AddedAt,
    SUM(1) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt)                                         AS RunningDefault,
    SUM(1) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt
                 ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)                                         AS RunningRows,
    SUM(1) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id
                 ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW)                                         AS RunningRowsTieBroken
FROM dbo.CollectionItems AS ci
ORDER BY ci.CollectionId, ci.AddedAt, ci.Id;
GO

-- 3. The three ideas together, with a join for the author: a collection's growth over time.
--    Safe version: ROWS frame plus a unique tie-breaker (Id), so the output is the same every run.
SELECT
    c.Name                                    AS Collection,
    q.Author,
    ci.AddedAt,
    SUM(1) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id
                 ROWS BETWEEN UNBOUNDED PRECEDING AND CURRENT ROW) AS ItemsSoFar,
    DATEDIFF(HOUR,
             LAG(ci.AddedAt) OVER (PARTITION BY ci.CollectionId ORDER BY ci.AddedAt, ci.Id),
             ci.AddedAt)                      AS HoursSincePrevious
FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes      AS q ON q.Id = ci.QuoteId
ORDER BY ci.CollectionId, ci.AddedAt, ci.Id;
GO
