-- File 02 (DOCKER and AZURE): tables, seed rows and a reset procedure.
-- Run it connected to DeadlockLab (sqlcmd -d DeadlockLab). No USE statement, so it also works on Azure.

CREATE TABLE dbo.Accounts
(
    Id      INT           NOT NULL CONSTRAINT PK_Accounts PRIMARY KEY,
    Owner   NVARCHAR(50)  NOT NULL,
    Balance DECIMAL(10,2) NOT NULL
);
GO

CREATE TABLE dbo.Orders
(
    Id        INT          NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    AccountId INT          NOT NULL,
    Status    NVARCHAR(20) NOT NULL
);
GO

-- Put the data back to the same starting point before every experiment.
CREATE OR ALTER PROCEDURE dbo.ResetLab
AS
BEGIN
    SET NOCOUNT ON;
    DELETE FROM dbo.Orders;
    DELETE FROM dbo.Accounts;
    INSERT INTO dbo.Accounts (Id, Owner, Balance) VALUES (1, N'Alice', 1000.00);
    INSERT INTO dbo.Orders   (Id, AccountId, Status) VALUES (1, 1, N'New');
END;
GO

EXEC dbo.ResetLab;
GO

SELECT Id, Owner, Balance FROM dbo.Accounts;
SELECT Id, AccountId, Status FROM dbo.Orders;
GO
