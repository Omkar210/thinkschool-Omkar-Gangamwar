-- File 02 (DOCKER AND AZURE): tables, seed data, and a reset procedure.
-- Run it connected to the IsoLab database (sqlcmd -d IsoLab). There is no USE statement on purpose:
-- Azure SQL Database refuses USE, so every script here relies on the connection's database.

CREATE TABLE dbo.Accounts
(
    Id      INT IDENTITY(1,1) CONSTRAINT PK_Accounts PRIMARY KEY,
    Owner   NVARCHAR(50)  NOT NULL,
    Balance DECIMAL(10,2) NOT NULL
);
GO

CREATE TABLE dbo.Orders
(
    Id         INT IDENTITY(1,1) CONSTRAINT PK_Orders PRIMARY KEY,
    CustomerId INT           NOT NULL,
    Amount     DECIMAL(10,2) NOT NULL
);
GO

-- Needed for the phantom-read demo. SERIALIZABLE protects the *range* "CustomerId = 1" by locking
-- the gaps between index keys (key-range locks). Without an index on CustomerId SQL Server would
-- have to lock the whole table, which also works but hides how range locking behaves.
CREATE INDEX IX_Orders_CustomerId ON dbo.Orders (CustomerId);
GO

-- Put the data back to the same starting point. Each anomaly script calls this first so you can
-- repeat any experiment as many times as you like.
CREATE OR ALTER PROCEDURE dbo.ResetLab
AS
BEGIN
    SET NOCOUNT ON;

    DELETE FROM dbo.Accounts;
    INSERT INTO dbo.Accounts (Owner, Balance) VALUES (N'Alice', 1000.00), (N'Bob', 1000.00);

    DELETE FROM dbo.Orders;
    INSERT INTO dbo.Orders (CustomerId, Amount) VALUES (1, 10.00), (1, 20.00), (1, 30.00), (2, 99.00);
END;
GO

EXEC dbo.ResetLab;
GO

SELECT Id, Owner, Balance FROM dbo.Accounts;
SELECT Id, CustomerId, Amount FROM dbo.Orders;
GO
