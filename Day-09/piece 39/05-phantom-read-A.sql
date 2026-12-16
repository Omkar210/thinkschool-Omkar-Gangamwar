-- ANOMALY 3: PHANTOM READ. This is SESSION A, the READER.
-- Run with a level, then start 05-phantom-read-B.sql in a second terminal within 2 seconds:
--   sqlcmd ... -v LEVEL="REPEATABLE READ" -i 05-phantom-read-A.sql
--   sqlcmd ... -v LEVEL="SERIALIZABLE"    -i 05-phantom-read-A.sql
--
-- A asks the same RANGE question twice ("how many orders does customer 1 have?").
-- A phantom is a NEW row that appears in the range between the two questions.
-- Different from a non-repeatable read: no row A already read was changed; a row A never saw
-- was inserted. REPEATABLE READ locks the rows A has read, but cannot lock rows that do not exist yet.

EXEC dbo.ResetLab;
GO

SET TRANSACTION ISOLATION LEVEL $(LEVEL);
BEGIN TRANSACTION;

DECLARE @First INT;
SELECT @First = COUNT(*) FROM dbo.Orders WHERE CustomerId = 1;
PRINT 'A: level = $(LEVEL)';
PRINT 'A: first count  for customer 1 = ' + CAST(@First AS VARCHAR(20)) + '. Waiting 10 seconds...';

WAITFOR DELAY '00:00:10';

DECLARE @Second INT;
SELECT @Second = COUNT(*) FROM dbo.Orders WHERE CustomerId = 1;
PRINT 'A: second count for customer 1 = ' + CAST(@Second AS VARCHAR(20));

IF @First <> @Second
    PRINT 'A: >>> PHANTOM READ: a new row appeared in the range inside one transaction.';
ELSE
    PRINT 'A: counts matched, anomaly prevented.';

COMMIT TRANSACTION;
GO
