-- File 08 (AZURE SQL DATABASE): read the deadlock graph captured by 07-azure-capture-graph.sql.
-- STATUS: written from the Azure SQL documentation, NOT yet run against a real Azure database.
-- Same three parts as 05-read-graph.sql; only the system views differ.
-- Run connected to DeadlockLab with sqlcmd -y 0 (do not add -W).

SET QUOTED_IDENTIFIER ON;
GO

-- Part 1: raw graph XML.
SELECT
    ev.value('@timestamp', 'datetime2')                           AS CapturedAtUtc,
    ev.query('(data[@name="xml_report"]/value/deadlock)[1]')     AS DeadlockGraph
FROM (
    SELECT CAST(st.target_data AS XML) AS TargetData
    FROM sys.dm_xe_database_session_targets AS st
    JOIN sys.dm_xe_database_sessions        AS s ON s.address = st.event_session_address
    WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
) AS x
CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev);
GO

-- Part 2: one row per process, victim marked.
SELECT
    p.value('@id', 'varchar(50)')                                 AS ProcessId,
    p.value('@spid', 'int')                                       AS SessionId,
    IIF(p.value('@id', 'varchar(50)') = d.value('(victim-list/victimProcess/@id)[1]', 'varchar(50)'),
        'VICTIM (rolled back)', 'survivor')                       AS Outcome,
    p.value('@waitresource', 'varchar(100)')                      AS WaitingFor,
    p.value('@isolationlevel', 'varchar(50)')                     AS IsolationLevel
FROM (
    SELECT ev.query('(data[@name="xml_report"]/value/deadlock)[1]') AS g
    FROM (
        SELECT CAST(st.target_data AS XML) AS TargetData
        FROM sys.dm_xe_database_session_targets AS st
        JOIN sys.dm_xe_database_sessions        AS s ON s.address = st.event_session_address
        WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
    ) AS x
    CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev)
) AS e
CROSS APPLY e.g.nodes('deadlock') AS dd(d)
CROSS APPLY d.nodes('process-list/process') AS pp(p);
GO

-- Part 3: lock owners and waiters (the cycle).
SELECT
    k.value('@objectname', 'varchar(100)')                        AS LockedObject,
    k.value('@mode', 'varchar(10)')                               AS OwnerMode,
    k.value('(owner-list/owner/@id)[1]', 'varchar(50)')           AS OwnerProcess,
    k.value('(waiter-list/waiter/@id)[1]', 'varchar(50)')         AS WaiterProcess
FROM (
    SELECT ev.query('(data[@name="xml_report"]/value/deadlock)[1]') AS g
    FROM (
        SELECT CAST(st.target_data AS XML) AS TargetData
        FROM sys.dm_xe_database_session_targets AS st
        JOIN sys.dm_xe_database_sessions        AS s ON s.address = st.event_session_address
        WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
    ) AS x
    CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev)
) AS e
CROSS APPLY e.g.nodes('deadlock/resource-list/keylock') AS kk(k);
GO
