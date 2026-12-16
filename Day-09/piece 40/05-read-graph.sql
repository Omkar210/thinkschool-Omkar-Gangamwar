-- File 05 (DOCKER): read the deadlock graph that Extended Events captured.
-- Run it connected to master, AFTER the repro. Use sqlcmd with -y 0 (unlimited width) so the XML is not cut off,
-- and do not combine it with -W (sqlcmd refuses -W together with -y).
--
-- sqlcmd starts with QUOTED_IDENTIFIER OFF, and SQL Server's XML methods (value, query, nodes) need it ON.
-- It must be set in its own batch, hence the GO right after it.

SET QUOTED_IDENTIFIER ON;
GO

-- Part 1: the raw graph. Save this XML to a .xdl file and SSMS can draw it as a picture.
SELECT
    ev.value('@timestamp', 'datetime2')                                   AS CapturedAtUtc,
    ev.query('(data[@name="xml_report"]/value/deadlock)[1]')             AS DeadlockGraph
FROM (
    SELECT CAST(st.target_data AS XML) AS TargetData
    FROM sys.dm_xe_session_targets AS st
    JOIN sys.dm_xe_sessions        AS s ON s.address = st.event_session_address
    WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
) AS x
CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev);
GO

-- Part 2: the same graph as a readable table. One row per process in the deadlock.
-- "process" = a session's transaction that is in the cycle. "waitresource" = the lock it is stuck on.
SELECT
    p.value('@id', 'varchar(50)')                                         AS ProcessId,
    p.value('@spid', 'int')                                               AS SessionId,
    IIF(p.value('@id', 'varchar(50)') = d.value('(victim-list/victimProcess/@id)[1]', 'varchar(50)'),
        'VICTIM (rolled back)', 'survivor')                               AS Outcome,
    p.value('@waitresource', 'varchar(100)')                              AS WaitingFor,
    p.value('@lockMode', 'varchar(10)')                                   AS WantsLockMode,
    p.value('@isolationlevel', 'varchar(50)')                             AS IsolationLevel
FROM (
    SELECT ev.query('(data[@name="xml_report"]/value/deadlock)[1]') AS g
    FROM (
        SELECT CAST(st.target_data AS XML) AS TargetData
        FROM sys.dm_xe_session_targets AS st
        JOIN sys.dm_xe_sessions        AS s ON s.address = st.event_session_address
        WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
    ) AS x
    CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev)
) AS e
CROSS APPLY e.g.nodes('deadlock') AS dd(d)
CROSS APPLY d.nodes('process-list/process') AS pp(p);
GO

-- Part 3: who owns which lock and who is waiting for it. This is the cycle itself.
SELECT
    k.value('@objectname', 'varchar(100)')                                AS LockedObject,
    k.value('@mode', 'varchar(10)')                                       AS OwnerMode,
    k.value('(owner-list/owner/@id)[1]', 'varchar(50)')                   AS OwnerProcess,
    k.value('(waiter-list/waiter/@id)[1]', 'varchar(50)')                 AS WaiterProcess,
    k.value('(waiter-list/waiter/@mode)[1]', 'varchar(10)')               AS WaiterMode
FROM (
    SELECT ev.query('(data[@name="xml_report"]/value/deadlock)[1]') AS g
    FROM (
        SELECT CAST(st.target_data AS XML) AS TargetData
        FROM sys.dm_xe_session_targets AS st
        JOIN sys.dm_xe_sessions        AS s ON s.address = st.event_session_address
        WHERE s.name = N'DeadlockCapture' AND st.target_name = N'ring_buffer'
    ) AS x
    CROSS APPLY x.TargetData.nodes('RingBufferTarget/event[@name="xml_deadlock_report"]') AS t(ev)
) AS e
CROSS APPLY e.g.nodes('deadlock/resource-list/keylock') AS kk(k);
GO
