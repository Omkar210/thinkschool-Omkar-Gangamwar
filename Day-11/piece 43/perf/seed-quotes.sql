-- Day 11: loads 100,000 quotes written by 1,000 authors (100 quotes each) so the slow endpoint
-- has enough data to hurt. Run it AFTER the API has started once (the API creates the tables).
-- Safe to run twice: it does nothing if the perf rows are already there.
--
-- Authors are interleaved (row i belongs to author i % 1000), so one author's quotes are spread
-- across the whole table, like real data written over time. Text is ~220-300 characters.
SET NOCOUNT ON;

IF EXISTS (SELECT 1 FROM Quotes WHERE OwnerId = 'perf-seed')
BEGIN
    PRINT 'Already seeded, nothing to do.';
    RETURN;
END;

WITH numbers AS (
    SELECT TOP (100000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i
    FROM sys.all_objects AS a
    CROSS JOIN sys.all_objects AS b
)
INSERT INTO Quotes (Author, [Text], IsDeleted, OwnerId)
SELECT
    CONCAT('Author ', RIGHT(CONCAT('0000', (i % 1000) + 1), 4)),
    CONCAT('Quote number ', i, ': ', REPLICATE('lorem ipsum dolor sit amet ', 8 + (i % 5))),
    0,
    'perf-seed'
FROM numbers;

SELECT COUNT(*) AS quotes, COUNT(DISTINCT Author) AS authors FROM Quotes;
