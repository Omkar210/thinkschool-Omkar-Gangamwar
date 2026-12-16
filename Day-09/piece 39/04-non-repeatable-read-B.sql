-- ANOMALY 2: NON-REPEATABLE READ. This is SESSION B, the WRITER.
-- No level variable needed: B is a plain auto-commit UPDATE. What changes between runs is
-- whether A's isolation level makes B wait.

-- Let A do its first read.
WAITFOR DELAY '00:00:03';
GO

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

UPDATE dbo.Accounts SET Balance = Balance + 100.00 WHERE Owner = N'Alice';

PRINT 'B: added 100 to Alice and COMMITTED (auto-commit) after waiting '
    + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
GO
