-- THE FIX. This is SESSION B (fixed version).
-- B now also takes Accounts first, then Orders: the same order as A.
-- B's work is identical to before, only the order of the two UPDATE statements changed.

DECLARE @StartedAt DATETIME2 = SYSDATETIME();

BEGIN TRY
    BEGIN TRANSACTION;

    PRINT 'B: asking for the Accounts lock first (A holds it, so B waits here, holding nothing) ...';
    UPDATE dbo.Accounts SET Balance = Balance - 20.00 WHERE Id = 1;     -- 1st: Accounts

    UPDATE dbo.Orders SET Status = N'PaidByB' WHERE Id = 1;              -- 2nd: Orders

    COMMIT TRANSACTION;
    PRINT 'B: COMMITTED after waiting/working ' + CAST(DATEDIFF(MILLISECOND, @StartedAt, SYSDATETIME()) AS VARCHAR(20)) + ' ms';
END TRY
BEGIN CATCH
    PRINT 'B: error ' + CAST(ERROR_NUMBER() AS VARCHAR(20)) + ': ' + ERROR_MESSAGE();
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
END CATCH;
GO
