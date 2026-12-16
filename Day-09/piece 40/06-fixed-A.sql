-- THE FIX. This is SESSION A (fixed version).
-- Rule: every transaction takes locks in the SAME order. Here the order is always Accounts, then Orders.
-- Start A first, then 06-fixed-B.sql in a second terminal within 5 seconds.
--
-- Why it works: a deadlock needs a CYCLE (A waits for B and B waits for A). If both sessions ask for
-- Accounts first, whoever gets it first also gets Orders without competition. The other session simply
-- waits at its FIRST statement, holding nothing, so nobody can be waiting for it. No cycle, no deadlock.

EXEC dbo.ResetLab;
GO

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

BEGIN TRY
    BEGIN TRANSACTION;

    UPDATE dbo.Accounts SET Balance = Balance - 10.00 WHERE Id = 1;     -- 1st: Accounts
    PRINT 'A: holds the Accounts lock. Pausing 10 seconds...';

    WAITFOR DELAY '00:00:10';

    UPDATE dbo.Orders SET Status = N'PaidByA' WHERE Id = 1;              -- 2nd: Orders

    COMMIT TRANSACTION;
    PRINT 'A: COMMITTED. Total ' + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
END TRY
BEGIN CATCH
    PRINT 'A: error ' + CAST(ERROR_NUMBER() AS VARCHAR(20)) + ': ' + ERROR_MESSAGE();
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
END CATCH;
GO

SELECT 'final state' AS Info, a.Balance, o.Status
FROM dbo.Accounts AS a
JOIN dbo.Orders   AS o ON o.AccountId = a.Id
WHERE a.Id = 1;
GO
