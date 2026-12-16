-- DEADLOCK REPRO. This is SESSION A.
-- Start A first, then start 04-deadlock-B.sql in a second terminal within 5 seconds.
--
-- A takes lock 1 (Accounts), waits, then asks for lock 2 (Orders).
-- B does the opposite: lock 2 (Orders) first, then lock 1 (Accounts).
-- After the pause each session holds the lock the other one wants. Neither can move: a deadlock.
-- SQL Server notices the cycle (it checks about every 5 seconds), picks the session that is cheaper to
-- roll back as the VICTIM, rolls it back, and sends it error 1205. The other session then continues.

EXEC dbo.ResetLab;
GO

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

BEGIN TRY
    BEGIN TRANSACTION;

    UPDATE dbo.Accounts SET Balance = Balance - 10.00 WHERE Id = 1;     -- lock 1: Accounts row
    PRINT 'A: holds the Accounts lock. Pausing 10 seconds so B can take the Orders lock...';

    WAITFOR DELAY '00:00:10';

    PRINT 'A: now asking for the Orders lock (B holds it) ...';
    UPDATE dbo.Orders SET Status = N'PaidByA' WHERE Id = 1;              -- lock 2: Orders row

    COMMIT TRANSACTION;
    PRINT 'A: COMMITTED. A survived. Total ' + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() = 1205
        PRINT 'A: >>> DEADLOCK VICTIM (error 1205). A was rolled back. ' + ERROR_MESSAGE();
    ELSE
        PRINT 'A: other error ' + CAST(ERROR_NUMBER() AS VARCHAR(20)) + ': ' + ERROR_MESSAGE();

    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
END CATCH;
GO

SELECT 'final state' AS Info, a.Balance, o.Status
FROM dbo.Accounts AS a
JOIN dbo.Orders   AS o ON o.AccountId = a.Id
WHERE a.Id = 1;
GO
