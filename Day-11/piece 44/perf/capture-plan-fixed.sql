-- Day 11 phase 4: the two statements EF Core sends in mode=single, run with the index in place.
-- Same method as capture-plan.sql. Run with: sqlcmd -y 0 -d Quotes -i capture-plan-fixed.sql -o plan-fixed-output.txt
SET NOCOUNT ON;
SET STATISTICS IO ON;
SET STATISTICS TIME ON;
SET STATISTICS XML ON;
GO

PRINT '##### QUERY 1 (unchanged text): list the first 50 authors';
EXEC sp_executesql
    N'SELECT TOP(@p) [q0].[Author]
FROM (
    SELECT DISTINCT [q].[Author]
    FROM [Quotes] AS [q]
    WHERE [q].[IsDeleted] = CAST(0 AS bit)
) AS [q0]
ORDER BY [q0].[Author]',
    N'@p int', @p = 50;
GO

PRINT '##### QUERY 2 (the fix): all quotes of those 50 authors in ONE query';
EXEC sp_executesql
    N'SELECT [q].[Id], [q].[Author], [q].[Text]
FROM [Quotes] AS [q]
WHERE [q].[IsDeleted] = CAST(0 AS bit) AND [q].[Author] IN (@authors1, @authors2, @authors3, @authors4, @authors5, @authors6, @authors7, @authors8, @authors9, @authors10, @authors11, @authors12, @authors13, @authors14, @authors15, @authors16, @authors17, @authors18, @authors19, @authors20, @authors21, @authors22, @authors23, @authors24, @authors25, @authors26, @authors27, @authors28, @authors29, @authors30, @authors31, @authors32, @authors33, @authors34, @authors35, @authors36, @authors37, @authors38, @authors39, @authors40, @authors41, @authors42, @authors43, @authors44, @authors45, @authors46, @authors47, @authors48, @authors49, @authors50)
ORDER BY [q].[Id]',
    N'@authors1 nvarchar(200), @authors2 nvarchar(200), @authors3 nvarchar(200), @authors4 nvarchar(200), @authors5 nvarchar(200), @authors6 nvarchar(200), @authors7 nvarchar(200), @authors8 nvarchar(200), @authors9 nvarchar(200), @authors10 nvarchar(200), @authors11 nvarchar(200), @authors12 nvarchar(200), @authors13 nvarchar(200), @authors14 nvarchar(200), @authors15 nvarchar(200), @authors16 nvarchar(200), @authors17 nvarchar(200), @authors18 nvarchar(200), @authors19 nvarchar(200), @authors20 nvarchar(200), @authors21 nvarchar(200), @authors22 nvarchar(200), @authors23 nvarchar(200), @authors24 nvarchar(200), @authors25 nvarchar(200), @authors26 nvarchar(200), @authors27 nvarchar(200), @authors28 nvarchar(200), @authors29 nvarchar(200), @authors30 nvarchar(200), @authors31 nvarchar(200), @authors32 nvarchar(200), @authors33 nvarchar(200), @authors34 nvarchar(200), @authors35 nvarchar(200), @authors36 nvarchar(200), @authors37 nvarchar(200), @authors38 nvarchar(200), @authors39 nvarchar(200), @authors40 nvarchar(200), @authors41 nvarchar(200), @authors42 nvarchar(200), @authors43 nvarchar(200), @authors44 nvarchar(200), @authors45 nvarchar(200), @authors46 nvarchar(200), @authors47 nvarchar(200), @authors48 nvarchar(200), @authors49 nvarchar(200), @authors50 nvarchar(200)',
    @authors1 = N'Author 0001', @authors2 = N'Author 0002', @authors3 = N'Author 0003', @authors4 = N'Author 0004', @authors5 = N'Author 0005', @authors6 = N'Author 0006', @authors7 = N'Author 0007', @authors8 = N'Author 0008', @authors9 = N'Author 0009', @authors10 = N'Author 0010', @authors11 = N'Author 0011', @authors12 = N'Author 0012', @authors13 = N'Author 0013', @authors14 = N'Author 0014', @authors15 = N'Author 0015', @authors16 = N'Author 0016', @authors17 = N'Author 0017', @authors18 = N'Author 0018', @authors19 = N'Author 0019', @authors20 = N'Author 0020', @authors21 = N'Author 0021', @authors22 = N'Author 0022', @authors23 = N'Author 0023', @authors24 = N'Author 0024', @authors25 = N'Author 0025', @authors26 = N'Author 0026', @authors27 = N'Author 0027', @authors28 = N'Author 0028', @authors29 = N'Author 0029', @authors30 = N'Author 0030', @authors31 = N'Author 0031', @authors32 = N'Author 0032', @authors33 = N'Author 0033', @authors34 = N'Author 0034', @authors35 = N'Author 0035', @authors36 = N'Author 0036', @authors37 = N'Author 0037', @authors38 = N'Author 0038', @authors39 = N'Author 0039', @authors40 = N'Author 0040', @authors41 = N'Author 0041', @authors42 = N'Author 0042', @authors43 = N'Author 0043', @authors44 = N'Author 0044', @authors45 = N'Author 0045', @authors46 = N'Author 0046', @authors47 = N'Author 0047', @authors48 = N'Author 0048', @authors49 = N'Author 0049', @authors50 = N'Author 0050';
GO
