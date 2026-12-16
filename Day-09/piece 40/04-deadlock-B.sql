-- DEADLOCK REPRO. This is SESSION B.
-- B takes the locks in the OPPOSITE order from A: Orders first, then Accounts. That is the whole bug.

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

BEGIN TRY
    BEGIN TRANSACTION;

    UPDATE dbo.Orders SET Status = N'PaidByB' WHERE Id = 1;              -- lock 2 first
    PRINT 'B: holds the Orders lock. Pausing 10 seconds so A can take the Accounts lock...';

    WAITFOR DELAY '00:00:10';

    PRINT 'B: now asking for the Accounts lock (A holds it) ...';
    UPDATE dbo.Accounts SET Balance = Balance - 20.00 WHERE Id = 1;     -- lock 1 second

    COMMIT TRANSACTION;
    PRINT 'B: COMMITTED. B survived. Total ' + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
END TRY
BEGIN CATCH
    IF ERROR_NUMBER() = 1205
        PRINT 'B: >>> DEADLOCK VICTIM (error 1205). B was rolled back. ' + ERROR_MESSAGE();
    ELSE
        PRINT 'B: other error ' + CAST(ERROR_NUMBER() AS VARCHAR(20)) + ': ' + ERROR_MESSAGE();

    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
END CATCH;
GO
