-- Phase 1: the BEFORE measurement. Run the query, then read its actual plan back with plain SQL.
-- The /* CoverQ1_before */ tag is how the second part finds this query's plan.
USE CoverLab;
SET NOCOUNT ON;
-- sqlcmd starts with QUOTED_IDENTIFIER OFF, and SQL Server's XML methods (value, exist, nodes) refuse
-- to run that way (Msg 1934). SSMS has it ON by default. The setting must be in its own batch before use.
SET QUOTED_IDENTIFIER ON;
GO

SET STATISTICS IO ON;
PRINT '--- Q1 BEFORE: the query needs OwnerId, CreatedAtUtc and IsDeleted, which IX_QuotesCov_Author does not hold';
-- The values go into variables so the 50 result rows are not printed; the plan is the same as a normal SELECT.
DECLARE @Id INT, @OwnerId NVARCHAR(100), @CreatedAtUtc DATETIME2;
SELECT /* CoverQ1_before */ @Id = Id, @OwnerId = OwnerId, @CreatedAtUtc = CreatedAtUtc
FROM dbo.QuotesCov
WHERE Author = N'Author 0042' AND IsDeleted = 0
OPTION (MAXDOP 1);
SET STATISTICS IO OFF;
GO

-- The plan, as a table. One row per operator (RelOp node in the plan XML), in plan order.
--   Operator        = what ran. A Key Lookup is stored as a Clustered Index Seek with Lookup="1"; this
--                     query labels it "Key Lookup (clustered)".
--   Executions      = how many times the operator ran. A Key Lookup runs once PER matching row.
--   ColumnsReturned = the columns the operator hands upward. For the Key Lookup these are exactly the
--                     columns the index was missing. (The lookup also reads IsDeleted to test the WHERE
--                     predicate, but that is a predicate, not an output column, so it is not listed here.)
-- DISTINCT because the batch can leave two identical rows in sys.dm_exec_query_stats.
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
WHERE st.text LIKE N'%CoverQ1_before%' AND st.text NOT LIKE N'%dm_exec_query_stats%'
ORDER BY NodeId;
GO
