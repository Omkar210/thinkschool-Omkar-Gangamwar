-- ANOMALY 2: NON-REPEATABLE READ. This is SESSION A, the READER.
-- Run with a level, then start 04-non-repeatable-read-B.sql in a second terminal within 2 seconds:
--   sqlcmd ... -v LEVEL="READ COMMITTED" -i 04-non-repeatable-read-A.sql
--   sqlcmd ... -v LEVEL="REPEATABLE READ" -i 04-non-repeatable-read-A.sql
--
-- A reads the SAME row twice inside ONE transaction. A well-behaved transaction expects the same
-- answer both times. A non-repeatable read is when committed work from another session changes
-- the answer between the two reads.

EXEC dbo.ResetLab;
GO

SET TRANSACTION ISOLATION LEVEL $(LEVEL);
BEGIN TRANSACTION;

DECLARE @First DECIMAL(10,2);
SELECT @First = Balance FROM dbo.Accounts WHERE Owner = N'Alice';
PRINT 'A: level = $(LEVEL)';
PRINT 'A: first read  of Alice = ' + CAST(@First AS VARCHAR(20)) + '. Waiting 10 seconds...';

WAITFOR DELAY '00:00:10';

DECLARE @Second DECIMAL(10,2);
SELECT @Second = Balance FROM dbo.Accounts WHERE Owner = N'Alice';
PRINT 'A: second read of Alice = ' + CAST(@Second AS VARCHAR(20));

IF @First <> @Second
    PRINT 'A: >>> NON-REPEATABLE READ: same row, same transaction, two different answers.';
ELSE
    PRINT 'A: reads matched, anomaly prevented.';

COMMIT TRANSACTION;
GO
