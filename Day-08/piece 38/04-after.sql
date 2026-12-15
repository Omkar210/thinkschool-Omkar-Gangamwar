-- Phase 2b: the AFTER measurement: the same query as 02-before.sql, now with the covering index.
-- First creates a small helper, dbo.ShowPlan, that prints the actual plan of a tagged query as a table
-- (the same plan-reading SQL that 02-before.sql runs inline). Later scripts reuse it.
USE CoverLab;
SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;  -- XML methods need it; sqlcmd defaults to OFF (see 02-before.sql)
GO

CREATE OR ALTER PROCEDURE dbo.ShowPlan @Tag NVARCHAR(100)
AS
BEGIN
    SET NOCOUNT ON;
    ;WITH XMLNAMESPACES (DEFAULT 'http://schemas.microsoft.com/sqlserver/2004/07/showplan')
    SELECT DISTINCT
        op.value('@NodeId', 'int') AS NodeId,
        CASE WHEN op.exist('IndexScan[@Lookup="1"]') = 1 THEN N'Key Lookup (clustered)'
             ELSE op.value('@PhysicalOp', 'nvarchar(60)') END AS Operator,
        op.value('(IndexScan/Object/@Index)[1]', 'nvarchar(128)') AS IndexUsed,
        op.value('(RunTimeInformation/RunTimeCountersPerThread/@ActualExecutions)[1]', 'int') AS Executions,
        op.value('(RunTimeInformation/RunTimeCountersPerThread/@ActualRows)[1]', 'int') AS ActualRows,
        op.query('data(OutputList/ColumnReference/@Column)').value('.', 'nvarchar(400)') AS ColumnsReturned
    FROM sys.dm_exec_query_stats AS qs
    CROSS APPLY sys.dm_exec_sql_text(qs.sql_handle) AS st
    CROSS APPLY sys.dm_exec_query_plan_stats(qs.plan_handle) AS pl
    CROSS APPLY pl.query_plan.nodes('//RelOp') AS x(op)
    WHERE st.text LIKE N'%' + @Tag + N'%'
      AND st.text NOT LIKE N'%dm_exec_query_stats%'
      AND st.text NOT LIKE N'%ShowPlan%'
    ORDER BY NodeId;
END
GO

SET STATISTICS IO ON;
PRINT '--- Q1 AFTER: the same query, now served by IX_QuotesCov_Author INCLUDE (OwnerId, CreatedAtUtc, IsDeleted)';
DECLARE @Id INT, @OwnerId NVARCHAR(100), @CreatedAtUtc DATETIME2;
SELECT /* CoverQ1_after */ @Id = Id, @OwnerId = OwnerId, @CreatedAtUtc = CreatedAtUtc
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO

EXEC dbo.ShowPlan N'CoverQ1_after';
GO
