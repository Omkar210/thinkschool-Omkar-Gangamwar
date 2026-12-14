-- Phase 2: three business questions, three set operators.
-- Method: name the two sets, then ask what relationship the question wants:
--   "in A but NOT in B" -> EXCEPT      "in A AND in B" -> INTERSECT      "in A OR B, combined" -> UNION
-- Rules every set operator enforces: both queries return the same number of columns, in the same
-- order, with compatible types; rows are compared WHOLE; the result has no duplicates (except UNION ALL);
-- ORDER BY may appear only once, at the very end, and sorts the combined result.
USE SetLab;
GO

-- Q1. Authors with quotes but no tags.                                          Operator: EXCEPT
--   Set A = authors that have a visible quote.
--   Set B = authors that have a visible quote carrying at least one tag.
--   "have quotes but no tags" = A minus B.
--   The question is about the AUTHOR: Marcus has one tagged and one untagged quote, so he has tags
--   and is not in the answer. Soft-deleted quotes are filtered on BOTH sides (raw SQL has no EF Core
--   query filter), otherwise Epictetus's deleted-but-tagged quote would change the sets.
SELECT q.Author
FROM dbo.Quotes AS q
WHERE q.IsDeleted = 0
EXCEPT
SELECT q.Author
FROM dbo.Quotes AS q
INNER JOIN dbo.QuoteTags AS qt ON qt.QuoteId = q.Id
WHERE q.IsDeleted = 0
ORDER BY Author;
GO

-- Q2. Authors in both the 'classic' and 'modern' sets.                          Operator: INTERSECT
--   Set A = authors with a visible quote in the 'classic' collection.
--   Set B = authors with a visible quote in the 'modern' collection.
--   "in both" = A and B. An author with two quotes in one collection still counts once.
SELECT q.Author
FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes      AS q ON q.Id = ci.QuoteId
WHERE c.Name = N'classic' AND q.IsDeleted = 0
INTERSECT
SELECT q.Author
FROM dbo.CollectionItems AS ci
INNER JOIN dbo.Collections AS c ON c.Id = ci.CollectionId
INNER JOIN dbo.Quotes      AS q ON q.Id = ci.QuoteId
WHERE c.Name = N'modern' AND q.IsDeleted = 0
ORDER BY Author;
GO

-- Q3. Combined distinct tag list across two categories (philosophy + self-help).   Operator: UNION
--   Set A = tag names in 'philosophy', Set B = tag names in 'self-help'. "combined" = A or B,
--   "distinct" = each name once. "resilience" exists in both categories, so UNION keeps it once.
--   The third category ('science') is simply not selected.
SELECT t.Name
FROM dbo.Tags AS t
WHERE t.Category = N'philosophy'
UNION
SELECT t.Name
FROM dbo.Tags AS t
WHERE t.Category = N'self-help'
ORDER BY Name;
GO
