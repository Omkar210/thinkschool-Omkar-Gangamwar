-- ANOMALY 3: PHANTOM READ. This is SESSION B, the WRITER.

-- Let A do its first count.
WAITFOR DELAY '00:00:03';
GO

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

INSERT INTO dbo.Orders (CustomerId, Amount) VALUES (1, 40.00);

PRINT 'B: inserted a new order for customer 1 and COMMITTED (auto-commit) after waiting '
    + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
GO
