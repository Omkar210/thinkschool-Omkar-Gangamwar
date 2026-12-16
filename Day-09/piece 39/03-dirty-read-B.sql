-- ANOMALY 1: DIRTY READ. This is SESSION B, the READER.
-- Run with the isolation level you want to test, for example:
--   sqlcmd ... -v LEVEL="READ UNCOMMITTED" -i 03-dirty-read-B.sql
--   sqlcmd ... -v LEVEL="READ COMMITTED"   -i 03-dirty-read-B.sql
-- $(LEVEL) is a sqlcmd variable: sqlcmd pastes the text in before sending the batch to the server.

-- Give session A time to start its transaction and update the row.
WAITFOR DELAY '00:00:03';
GO

SET TRANSACTION ISOLATION LEVEL $(LEVEL);

DECLARE @StartedAt DATETIME2 = SYSDATETIME();
DECLARE @Balance   DECIMAL(10,2);

SELECT @Balance = Balance FROM dbo.Accounts WHERE Owner = N'Alice';

PRINT 'B: level = $(LEVEL)';
PRINT 'B: read Alice = ' + CAST(@Balance AS VARCHAR(20))
    + ' after waiting ' + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
GO
