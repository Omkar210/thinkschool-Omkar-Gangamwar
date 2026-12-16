-- ANOMALY 1: DIRTY READ. This is SESSION A, the WRITER.
-- Start A first, then start 03-dirty-read-B.sql in a second terminal within 2 seconds.
--
-- A changes Alice's balance but has not committed. If B can see 500, B has read data that may
-- never officially exist (A is about to roll it back).

EXEC dbo.ResetLab;
GO

BEGIN TRANSACTION;

UPDATE dbo.Accounts SET Balance = 500.00 WHERE Owner = N'Alice';
PRINT 'A: set Alice to 500 but did NOT commit. Holding the transaction open for 15 seconds...';

WAITFOR DELAY '00:00:15';

ROLLBACK TRANSACTION;
PRINT 'A: ROLLED BACK. Alice is officially still 1000. The 500 never existed.';
GO

SELECT Owner, Balance FROM dbo.Accounts WHERE Owner = N'Alice';
GO
