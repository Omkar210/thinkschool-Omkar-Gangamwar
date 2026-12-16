-- File 07 (AZURE SQL DATABASE): start a DATABASE-scoped Extended Events session for deadlock graphs.
-- STATUS: written from the Azure SQL documentation, NOT yet run against a real Azure database.
--
-- Azure SQL Database has no server-level sessions (no "ON SERVER", no sys.dm_xe_sessions).
-- The same idea exists at database level: CREATE EVENT SESSION ... ON DATABASE, and the views are
-- sys.dm_xe_database_sessions / sys.dm_xe_database_session_targets.
-- Run it connected to the DeadlockLab database (sqlcmd -d DeadlockLab).

IF EXISTS (SELECT 1 FROM sys.database_event_sessions WHERE name = N'DeadlockCapture')
    DROP EVENT SESSION DeadlockCapture ON DATABASE;
GO

CREATE EVENT SESSION DeadlockCapture ON DATABASE
ADD EVENT sqlserver.xml_deadlock_report
ADD TARGET package0.ring_buffer (SET max_memory = 4096)
WITH (STARTUP_STATE = OFF);
GO

ALTER EVENT SESSION DeadlockCapture ON DATABASE STATE = START;
GO

SELECT name, create_time FROM sys.dm_xe_database_sessions WHERE name = N'DeadlockCapture';
GO
