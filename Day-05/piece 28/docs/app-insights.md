# Azure Application Insights (Day-04 piece 25)

The API sends its traces, metrics and logs to Azure Application Insights through the same
OpenTelemetry pipeline as piece 24. The connection string is **never in the repository**: it is a
Key Vault secret, read at startup.

## How it fits together

```
Program.cs
 1. AddKeyVaultSecrets(KeyVault:Uri, DefaultAzureCredential)   -> secret "ApplicationInsights--ConnectionString"
                                                                  becomes config "ApplicationInsights:ConnectionString"
 2. AddTracing(...)             (piece 24: ASP.NET Core, EF Core, HttpClient, our "verify-password" span)
 3. AddAzureMonitorTelemetry()  -> only if a connection string exists: UseAzureMonitor(...)
 4. AddSerilog(..., writeToProviders: true)  -> every Serilog line also goes to OpenTelemetry's logger,
                                                 which is how logs reach the "traces" table
```

| Environment | `KeyVault__Uri` | Result |
|---|---|---|
| Tests, CI, plain local run | not set | no Key Vault call, no Azure Monitor, app behaves as in piece 24 |
| Local run against Azure | `https://<vault>.vault.azure.net/` | secret read with your `az login` account |
| Azure App Service | same | secret read with the app's managed identity (needs "Key Vault Secrets User") |

If `KeyVault__Uri` is set but the vault cannot be read (wrong address, no permission, offline),
startup **fails** with the Azure error instead of running silently without telemetry.

## Differences from the assignment text

- The package is `Azure.Monitor.OpenTelemetry.AspNetCore` (1.6.0), not `Microsoft.Azure.Monitor...`.
- There is no `AddAzureMonitor()`; the call is `services.AddOpenTelemetry().UseAzureMonitor(...)`.
- Two more packages are needed for Key Vault: `Azure.Identity` and
  `Azure.Extensions.AspNetCore.Configuration.Secrets`.

## Azure resources (resource group `rg-thinkschool-observability`, Central India)

| Resource | Notes |
|---|---|
| Log Analytics workspace `log-quotesapi` | 30-day retention, **daily cap 0.1 GB** so a free-trial bill cannot run away |
| Application Insights `appi-quotesapi` | workspace-based |
| Key Vault `kv-quotes-825b15` | RBAC mode, soft delete; secret `ApplicationInsights--ConnectionString` |
| Role assignment | "Key Vault Secrets Officer" for the developer, on this vault only |

Key Vault secret names cannot contain `:`, so `--` stands for it.

## KQL

The assignment's query works as written (`UserId` is a string property):

```kusto
traces
| where timestamp > ago(15m)
| where customDimensions.UserId == "1"
| order by timestamp asc
```

Real result from the run on 10 Dec 2026 (3 logins and 1 wrong password):

```
User 1 logged in                          operation_Id f8eaa159...
User 1 logged in                          operation_Id fe66be04...
User 1 logged in                          operation_Id d29a43d5...
Login failed: wrong password for user 1   operation_Id 600e9ec4...
```

One request with its SQL calls, the custom span and its log lines, joined by operation id:

```kusto
let op = toscalar(traces | where timestamp > ago(30m) and message has "logged in"
                  | top 1 by timestamp desc | project operation_Id);
union requests, dependencies, traces
| where operation_Id == op
| order by timestamp asc
| project timestamp, itemType, what = coalesce(name, substring(message, 0, 40)), duration
```

Result (shortened): `request POST /api/auth/login 259.7 ms`, SQL dependencies of 2-7 ms,
`dependency verify-password 245.0 ms` (the password hash, the slow part), the EF Core log lines,
`trace User 1 logged in`, `trace HTTP POST /api/auth/login responded ...`.

Response time of the endpoint the alert watches:

```kusto
requests
| where timestamp > ago(1h) and name == "POST /api/quotes/"
| summarize avg_ms = avg(duration), p95_ms = percentile(duration, 95), n = count() by bin(timestamp, 5m)
```

Note the request name: ASP.NET Core reports the route as `POST /api/quotes/` (trailing slash),
because the endpoint is mapped under a route group.

## Alert: average response time of POST /api/quotes above 500 ms over 5 minutes

Created on 10 Dec 2026, in the resource group, scoped to `appi-quotesapi`:

| Part | Value |
|---|---|
| Action group `ag-quotesapi-email` | e-mail receiver (the owner's address) |
| Rule `alert-post-quotes-slow` | log-search alert, severity 2, evaluated every 5 min over a 5 min window |
| Query | `requests \| where name == 'POST /api/quotes/' \| summarize avg_ms = avg(duration)` |
| Condition | `avg_ms` GreaterThan 500 |

Why a log-search alert and not a metric alert: the standard `requests/duration` metric has no
per-endpoint dimension (its dimensions are result code, success, role name and similar), so a
metric alert cannot say "only POST /api/quotes". The `az monitor metrics alert create` attempt
with `request/name` was rejected by Azure for exactly that reason.

The rule was created with `az rest` (a PUT of a `Microsoft.Insights/scheduledQueryRules`
resource, API 2022-06-15), which needs no CLI extension. With no matching requests in a window
the query returns no value, so a quiet period does not alert.

Not tested: the alert has not been made to fire (that needs a 500 ms average, and the endpoint
averages about 11 ms).

## Decisions and problems found while testing

1. **Logs vanished for requests without a `traceparent` header.** A test against a fake
   ingestion endpoint passed (it always sent a `traceparent`), but the first real run showed the
   request and its spans in Azure and *no log lines* except startup ones. The distro drops logs
   that belong to a trace it does not consider sampled; a request that starts its own trace
   (curl, a browser) is one. `EnableTraceBasedLogsSampler = false` fixes it, and the test now runs
   both with and without `traceparent`.
2. **Duplicate instrumentation.** Our tracing and the distro both add ASP.NET Core
   instrumentation; the test asserts exactly one `RequestData` per request. It stays one.
3. **Serilog and OpenTelemetry logs.** `writeToProviders: true` forwards Serilog events to the
   OpenTelemetry logger; `ClearProviders()` first, so the console is not written twice.
4. **Hermetic tests.** The distro's Statsbeat, Live Metrics and offline disk cache are switched
   off in the export test, so it needs no Azure account and no internet.
5. **Development logs are verbose** (EF Core at Debug), and they all reach App Insights from a
   Development run. In production the level is Information from `appsettings.json`.

## Mutation checks (each change made, tests run, change reverted)

| # | Change | Result |
|---|---|---|
| A1 | `UseAzureMonitor` never called | export test fails |
| A2 | `writeToProviders: false` | export test fails (no log line) |
| A3 | ASP.NET Core instrumentation added twice | **survived**: still one request item. Not investigated further; the test does prove there is exactly one in the real configuration |
| A4 | connection-string key ignored | export test fails |
| A5 | trace-based log sampling left on | the no-`traceparent` case fails |
| K1 | secrets never added to configuration | 2 unit tests fail |
| K2 | plain `http://` vault accepted | https test fails |
| K3 | blank vault address still builds a client | 4 tests fail |
| K4 | `Program.cs` never calls `AddKeyVaultSecrets` | startup test fails |

## Run it against your own Azure

```powershell
az login
$env:KeyVault__Uri = "https://<your-vault>.vault.azure.net/"
dotnet run --project QuotesApi        # plus your usual connection string and JWT key
```

Telemetry reaches Azure within about a minute.

## Clean-up

Deleting the resource group removes everything created here (App Insights, the workspace and the
vault; the vault name stays reserved for 90 days because of soft delete):

```powershell
az group delete -n rg-thinkschool-observability --yes
```
