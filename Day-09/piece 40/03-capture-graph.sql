-- File 03 (DOCKER): start an Extended Events session that records deadlock graphs.
-- Run it connected to master BEFORE the repro. It keeps the graphs in memory (ring_buffer target).
--
-- Why Extended Events and not trace flag 1222?
--   Trace flag 1222 writes the graph as text into the SQL Server error log. It still works but it is the
--   older way, it is server-wide, and it does not exist on Azure SQL Database.
--   Extended Events (XE) is the current way: you choose the event, you choose where it is stored,
--   and the graph arrives as XML you can query with ordinary SQL.
--
-- Note: SQL Server's built-in system_health session already records xml_deadlock_report. We create our own
-- small session so the lab does not depend on it and the result is easy to find and clear.

IF EXISTS (SELECT 1 FROM sys.server_event_sessions WHERE name = N'DeadlockCapture')
    DROP EVENT SESSION DeadlockCapture ON SERVER;
GO

CREATE EVENT SESSION DeadlockCapture ON SERVER
ADD EVENT sqlserver.xml_deadlock_report
ADD TARGET package0.ring_buffer (SET max_memory = 4096)   -- keep up to 4 MB of events in memory
WITH (STARTUP_STATE = OFF);
GO

ALTER EVENT SESSION DeadlockCapture ON SERVER STATE = START;
GO

SELECT s.name AS SessionName, s.create_time
FROM sys.dm_xe_sessions AS s
WHERE s.name = N'DeadlockCapture';
GO
