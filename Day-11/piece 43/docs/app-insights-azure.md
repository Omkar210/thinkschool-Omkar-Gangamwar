# Verify in Application Insights with KQL (Day 5, piece 31)

Piece 25 sent telemetry from a laptop. Here the **deployed** app (piece 30, Azure Container Apps)
sends it, and I read it back with the assignment's first KQL query.

## Wiring (what changed in the repo)

`APPLICATIONINSIGHTS_CONNECTION_STRING` is the name the app already reads (piece 25,
`TelemetryServiceExtensions`). The Bicep now accepts it as a `@secure()` parameter, stores it as a Container Apps
secret (`appinsights-connection`) and passes it to the container with `secretRef`. Empty = no telemetry,
as before. The value is in azd's git-ignored environment, not in the repo.

```powershell
azd env set APPLICATIONINSIGHTS_CONNECTION_STRING <value from "az monitor app-insights component show ...">
azd provision --preview     # shows: secrets changed, containers changed
azd provision               # new revision with the setting; the app is reachable again
```

azd did **not** create an App Insights resource (my Bicep does not define one, and the Container Apps environment
is the existing one), so I linked the app to the existing `appi-quotesapi` from piece 25. Read back from Azure:
env vars `... APPLICATIONINSIGHTS_CONNECTION_STRING`, secrets `sql-connection, jwt-signing-key, appinsights-connection`.

## Traffic

About 07:00 UTC I sent 32 requests to the deployed app: `/health` (13), the quotes list (8, plus one
with an invalid page size), `GET /api/quotes/999` (3), `POST /api/quotes` without a token (3), a failed
login (3) and the collection endpoint (1). All answered as expected (200, 400, 404, 401).

## The assignment's query, on the real data

```kusto
requests
| where timestamp > ago(30m)
| summarize count(), p50=percentile(duration, 50), p99=percentile(duration, 99) by name
| order by p99 desc
```

```text
name                                  count_   p50     p99
POST /api/auth/login                       2    681.7  1360.8   <- BCrypt is slow on purpose (piece 24's verify-password span)
GET /health                               15      0.7   111.0
GET /api/collections/{id:int}/quotes       1     97.9    97.9   <- the first call also pays the cold database
GET /api/quotes/                           4      7.7    97.4
POST /api/quotes/                          2      2.3    59.1
GET /api/quotes/{id:int}                   1      3.8     3.8
```

(milliseconds). Data check: every row has `cloud_RoleName` = the container app, and logs and SQL calls
arrived too: in the workspace, in the last 30 minutes, `AppRequests`, `AppDependencies` and `AppTraces` all had rows,
and the log line "Login failed: unknown email" carries the same `OperationId` as its request.

### Two things that make these numbers different from what I sent

1. **`/health` is also called by the platform.** I sent 13; the container log shows 20. The extra calls are
   the container's liveness probe (piece 30), every 30 seconds. Probes count as requests.
2. **Application Insights recorded only 25 of the 40 requests in the container's own log** (the log is the
   ground truth; it counted 40 including probes). All recorded rows have `itemCount = 1`, so nothing is
   marked as sampled, yet requests are missing. I tested one hypothesis, the Azure Monitor distribution's rate-limited
   trace sampling (its `TracesPerSecond` option; the package documents it as the number of traces per second to
   sample when using rate-limited sampling):

   | sent to a distinct URL | recorded |
   |---|---|
   | 25 requests, about 2 per second | **25** |
   | 25 requests as a concurrent burst | **6** |

   So bursts above a few requests per second are thinned out, and the **counts are undercounts**. The percentiles of
   what is kept stay usable, but do not report `count()` as the traffic volume. I did not change the app: lowering the
   sampling costs money at higher traffic, and I have not tested the option. I did not confirm the exact default rate.

## Saved as a function

The Logs blade of a **workspace-based** Application Insights reads the Log Analytics workspace, where the tables are
named differently: `requests` becomes `AppRequests`, `timestamp` becomes `TimeGenerated`, `duration` becomes `DurationMs`
(still milliseconds), `name` becomes `Name`. The same data gives the same numbers: I ran both forms, login p50 681.7 and p99 1360.8 in both.

```kusto
AppRequests
| where TimeGenerated > ago(1m * lookbackMinutes)
| summarize requests = count(), p50 = percentile(DurationMs, 50), p99 = percentile(DurationMs, 99) by Name
| order by p99 desc
```

```powershell
az monitor log-analytics workspace saved-search create -g rg-thinkschool-observability `
  --workspace-name log-quotesapi -n endpoint-latency --category QuotesApi `
  --display-name "Endpoint latency (count, p50, p99 by name)" `
  --saved-query "<the query above>" --fa EndpointLatency --func-param "lookbackMinutes:int = 30"
```

Use it: `EndpointLatency()` (last 30 minutes) or `EndpointLatency(5)`. Both returned rows. The first call came a few
seconds after creation and failed with "Unknown function" (not registered yet); retrying worked.

## Backend concepts

- **Why p50 and p99, not the average:** latency has a long tail. p50 is the typical request; p99 is the slowest 1 in 100, which is
  what a user having a bad time sees. An average hides both. With 2 requests (login) a "p99" is just the slowest one: percentiles
  need volume to mean anything.
- **Sampling:** at scale you cannot keep every trace, so the SDK keeps a fraction. Counts from sampled data must be
  multiplied back by the sampling weight (`itemCount`); a sampler that does not record its weight silently undercounts, as seen here.
- **A function is a saved query with parameters** (Python: a function you call, not a snippet you paste). The team reuses one
  definition instead of ten copies that drift.
- **Same data, two schemas:** classic Application Insights (`requests`) vs workspace-based (`AppRequests`). New resources are workspace-based.

## Interview question

**"Your dashboard says p99 latency is 1.4 s and the request count looks low. Do you trust it?"**
First ask whether the data is complete: compare with a ground truth (the app's own request log or the load balancer), and check
sampling (`itemCount`). Percentiles of a sample are usually still representative; counts are not. Then check what is included:
probes and health checks count as requests, and a handful of requests gives a meaningless p99.

## If this happens to you (playbook)

1. Nothing in the query? Wait: ingestion takes 2 to 5 minutes. Widen `ago()`. Check the app's connection string is set (read the env var names back).
2. Counts look low: compare with the container log; test with a slow vs burst experiment as above.
3. Wrong table or column names: classic (`requests`) vs workspace (`AppRequests`) schema depends on where you open Logs.
4. Always filter by role (`AppRoleName`) so local test data and the deployed app do not mix.
5. Save queries you re-run as functions, with a parameter for the time window.

## Limits and honest gaps

- I ran the queries through the Application Insights / Log Analytics APIs, not by clicking in the portal's Logs tab (no screenshot).
- The deployed app uses the shared `appi-quotesapi` from piece 25. Table retention there is 4 days, so this data disappears in days.
- The undercounting is explained by one tested experiment, not a proven root cause; the default sampling rate was not confirmed.
- No authenticated traffic: the Azure deployment has no dev user and Entra values are placeholders, so every write request was a 401.
- The app is shut down again (all revisions deactivated); the function and the data stay.
