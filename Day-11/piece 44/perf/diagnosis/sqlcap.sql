SET NOCOUNT ON;
DECLARE @i int = 0;
WHILE @i < 150
BEGIN
  SELECT q.Id, q.Author, q.Text INTO #t FROM Quotes q
  WHERE q.IsDeleted = 0 AND q.Author IN (SELECT 'Author ' + RIGHT('000' + CAST(n AS varchar(4)), 4) FROM (SELECT TOP 50 ROW_NUMBER() OVER (ORDER BY (SELECT 1)) AS n FROM sys.all_objects) x)
  ORDER BY q.Id;
  DROP TABLE #t;
  SET @i += 1;
END
