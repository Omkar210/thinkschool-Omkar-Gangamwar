# Structured, correlated logging with Serilog (Day 4, piece 23)

Serilog replaces the default .NET logger. The code still logs through `ILogger<T>`; only the
implementation behind it changed.

## The two rules

### 1. Structured

```csharp
logger.LogInformation("User {UserId} logged in", user.Id);   // OK
logger.LogInformation($"User {user.Id} logged in");          // build error CA2254
```

The first form keeps `UserId = 7` as its own typed property, so a log search can filter on
`UserId == 7`. The second turns the value into text inside a sentence, so you can only search it
as text. `.editorconfig` raises the SDK's analyzer CA2254 from a suggestion to a build **error**,
so an interpolated log message can't be merged.

Python comparison: `structlog.info("user_logged_in", user_id=7)` vs `logging.info(f"User {7} logged in")`.

### 2. Correlated

Every line written while handling one request carries the request's `TraceId`:

Real console output (`dotnet run`, Production, a local SQL Server container), for a failed login
and then an unauthenticated POST:

```text
[12:03:34 INF] Microsoft.Hosting.Lifetime TraceId= Now listening on: http://localhost:5299
[12:03:36 INF] QuotesApi.Auth.AuthService TraceId=92a7e9bc61d993a524dad71b629db348 Login failed: unknown email
[12:03:36 INF] Serilog.AspNetCore.RequestLoggingMiddleware TraceId=92a7e9bc61d993a524dad71b629db348 HTTP POST /api/auth/login responded 401 in 616.4290 ms
[12:03:36 INF] Serilog.AspNetCore.RequestLoggingMiddleware TraceId=dcc658097bf76bbbf43a960b73d2e809 HTTP POST /api/quotes responded 401 in 12.6371 ms
```

The two login lines share one id; the next request has another; a startup line has none. No
Microsoft.AspNetCore Information lines and no SQL: Production levels.

How it works:

| Piece | Where | What it does |
|---|---|---|
| `TraceIdLoggingMiddleware` | first in the pipeline | `LogContext.PushProperty("TraceId", ...)` around the rest of the request |
| `.Enrich.FromLogContext()` | `Program.cs` | copies pushed properties onto every log event |
| `UseSerilogRequestLogging` | inside the TraceId middleware | one summary line per request, carrying the id |

`LogContext` is ambient state that flows through `await` (AsyncLocal, like Python's
`contextvars`), so no method has to pass the id along.

### Which id, and why it differs from the assignment's snippet

The assignment pushes `ctx.TraceIdentifier`. By default that is a server-local value
(`0HN7...:00000001`). ASP.NET Core also starts an `Activity` per request with a **W3C trace id**
(32 hex characters), and that is the id OpenTelemetry and Application Insights use (`operation_Id`).
It also continues a caller's id when the request carries a `traceparent` header. The middleware
copies the W3C id into `TraceIdentifier` and then pushes it, so:

- the log lines,
- the `traceId` in every error response (`ExceptionHandlingMiddleware` already returns
  `TraceIdentifier`), and
- the traces of the next piece (OpenTelemetry / App Insights)

all share one id. A client who reports the `traceId` from an error body leads straight to that
request's log lines (`LogCorrelationTests.ErrorResponseTraceId_FindsThatRequestsLogLines`).

The middleware uses `await` inside the `using` block, not the snippet's `return next();`. The
async form keeps the property pushed until the whole pipeline has finished, which is easier to
reason about than relying on how a returned Task captures the context.

## Levels per category (appsettings)

| Category | Production (`appsettings.json`) | Development (`appsettings.Development.json`) |
|---|---|---|
| default (our code: `QuotesApi.*`) | Information | Information |
| `Microsoft.AspNetCore` | Warning | Warning |
| `Microsoft.EntityFrameworkCore.Database.Command` (the SQL) | Warning | **Debug** |

EF Core logs executed SQL at Information, so with only a "Default: Information" rule the SQL would
show in production too. The override turns it down there; Development turns it back on.
`Microsoft.AspNetCore` at Warning removes its per-request Information lines; the single Serilog
request summary replaces them.

The old `"Logging": { "LogLevel": ... }` section was removed: with Serilog as the logger it
is no longer read, and two places for levels invite confusion.

## Design decisions

- **Serilog.AspNetCore 10.0.0, not 11.0.1.** Serilog's major version follows .NET. 11.x pulls in
  .NET 11 libraries (Microsoft.Extensions.DependencyModel 11 → System.Text.Json 11.0.0, which has
  a high-severity advisory, GHSA-jhxf-6qff-p2jg) into this net10.0 app. With 10.0.0, the
  vulnerable-package list is the same as piece 22's (two existing transitive advisories).
- **`preserveStaticLogger: true` + request logging through the host's logger.** Serilog's request
  logging uses the global static `Log.Logger` by default. Integration tests run many hosts in
  parallel, and they would overwrite that one global and write into each other's logs. Each host
  now keeps its own logger.
- **Tests read logs through Serilog.** The test capture (`CapturingLogSink`) is a Serilog sink added
  with `ReadFrom.Services`. It sits after the real level rules, so tests see what the console would.
  The two existing tests that check log events (refresh-token reuse, concurrent refresh) now use it.
- `Serilog.Sinks.ApplicationInsights` is not added yet (the assignment says "later").

## Evidence

- Tests: 166 unit + 109 integration, all passing (piece 22 had 164 + 104).
  - `LogCorrelationTests` (5): one TraceId per request, shared across AuthService, EF Core and the
    request summary, different between two requests; the error-response traceId finds the
    request's lines; `UserId` is a typed property; Production hides Microsoft.AspNetCore Information
    and EF SQL; Development shows EF SQL.
  - `TraceIdLoggingMiddlewareTests` (2): W3C id used when there is an Activity; without one,
    `TraceIdentifier` is kept; the id survives an `await` and is gone after the request.
- Coverage (merged): 98.7% lines, 97.5% branches; `TraceIdLoggingMiddleware` and `Program` 100%.
- Mutation checks (each change made, tests run, file restored):

  | # | Mutation | Caught by |
  |---|---|---|
  | M1 | remove `.Enrich.FromLogContext()` | EveryLogLineOfARequest…, ErrorResponseTraceId… |
  | M2 | don't copy the W3C id into `TraceIdentifier` | WithARequestActivity… (unit), EveryLogLineOfARequest…, ErrorResponseTraceId… |
  | M3 | remove the `Microsoft.AspNetCore: Warning` override | Production_LogsOurCodeAtInformation… |
  | M4 | EF SQL at Information in production | Production_LogsOurCodeAtInformation… |
  | M5 | no Debug EF override in Development | Development_AlsoLogsEfCoreSql, EveryLogLineOfARequest… |
  | M6 | remove `TraceIdLoggingMiddleware` | EveryLogLineOfARequest…, ErrorResponseTraceId… |
  | M7 | request logging registered before the TraceId middleware | EveryLogLineOfARequest…, ErrorResponseTraceId… |
  | M8 | `LogInformation($"User {user.Id} logged in")` | build fails: error CA2254 |

## What would break this

- Work started outside the request flow (`Task.Run` fire-and-forget, a background queue) still
  copies the LogContext at the moment it starts, but a `BackgroundService` has no request and
  so no TraceId.
- A caller can choose the trace id by sending `traceparent`. It is validated as hex, so it can't
  inject text into logs, but ids from outside are not proof of anything.
- Startup lines (migrations, dev-user seeding) have no TraceId; that is expected.
