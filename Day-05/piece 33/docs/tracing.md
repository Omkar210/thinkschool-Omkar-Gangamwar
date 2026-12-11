# OpenTelemetry tracing (Day 4, piece 24)

Every request becomes a **trace**: a tree of **spans** (timed units of work) that share one TraceId.

```text
POST /api/auth/login                         server span    (ASP.NET Core instrumentation)
 ├─ quotes  SELECT ... FROM Users            client span    (EF Core instrumentation)
 ├─ verify-password  user.id=1               internal span  (our ActivitySource)
 └─ quotes  INSERT INTO RefreshTokens        client span    (EF Core instrumentation)
```

Python comparison: `opentelemetry-sdk` with `FastAPIInstrumentor` + `SQLAlchemyInstrumentor`, and
`tracer.start_as_current_span("verify-password")` for the custom span.

## Setup

Packages:

| Package | Version | Why |
|---|---|---|
| OpenTelemetry.Extensions.Hosting | 1.21.0 | `AddOpenTelemetry()`, the tracer provider's lifetime follows the host |
| OpenTelemetry.Instrumentation.AspNetCore | 1.21.0 | one server span per request |
| OpenTelemetry.Instrumentation.EntityFrameworkCore | **1.21.0-beta.2** | one span per SQL command; this package has no stable release yet |
| OpenTelemetry.Instrumentation.Http | 1.21.0 | outbound HttpClient calls (here: Entra's OpenID metadata download) |
| OpenTelemetry.Exporter.OpenTelemetryProtocol | 1.21.0 | `AddOtlpExporter()`; not named in the assignment, but it is where that method lives |

No new vulnerable packages (`dotnet list package --vulnerable` is the same as piece 23).

`Extensions/TelemetryServiceExtensions.cs`:

```csharp
services.AddOpenTelemetry()
    .ConfigureResource(resource => resource.AddService("QuotesApi"))
    .WithTracing(tracing =>
    {
        tracing
            .AddSource(QuotesApiTelemetry.ActivitySource.Name)   // our own spans
            .AddAspNetCoreInstrumentation()
            .AddEntityFrameworkCoreInstrumentation()
            .AddHttpClientInstrumentation();

        if (!string.IsNullOrWhiteSpace(configuration["OTEL_EXPORTER_OTLP_ENDPOINT"]))
            tracing.AddOtlpExporter();
    });
```

**Different from the assignment's snippet:** the OTLP exporter is added only when
`OTEL_EXPORTER_OTLP_ENDPOINT` is set. Without a collector it would retry `localhost:4317` forever
and fill the logs with export errors (tests, CI, a laptop without Jaeger). Spans and TraceIds still
exist either way; only the sending is skipped.

## Custom span: `verify-password`

`AuthService.VerifyPassword` wraps BCrypt in a span. BCrypt is deliberately slow CPU work that no
automatic instrumentation sees; without the span a slow login shows an unexplained gap between the
database spans.

```csharp
using Activity? activity = QuotesApiTelemetry.ActivitySource.StartActivity("verify-password");
if (userId is not null) activity?.SetTag("user.id", userId.Value);
bool valid = BCrypt.Net.BCrypt.Verify(password, passwordHash);
activity?.SetTag("auth.password_valid", valid);
```

- `ActivitySource` / `Activity` are .NET's built-in tracing types; OpenTelemetry records them only
  because the source is registered with `AddSource`. With no listener, `StartActivity` returns
  null (cheap), hence `activity?.`.
- Tags: the user id, and only when the email matched a user, plus the result. Never the email or
  the password: traces leave the process. The dummy check for an unknown email (equal timing) is
  traced too, without a user id.

## Logs and traces share one TraceId

ASP.NET Core's request Activity *is* the OpenTelemetry server span. `TraceIdLoggingMiddleware`
(piece 23) already puts that Activity's TraceId on every Serilog line, so a TraceId from a log
search opens the trace, and no extra code is needed. A caller's `traceparent` header is continued:
the request joins the caller's trace.

## Evidence

- Tests: 166 unit + 113 integration pass (piece 23: 166 + 109), run twice in a row.
  - `TracingTests` (3): a login is one trace that continues the caller's `traceparent`, with
    `http.route`, status 200, EF Core client spans and `verify-password` under the request; the
    Serilog line has the trace's TraceId; for an unknown email the span has no user id and no
    span tag anywhere contains the email.
  - `OtlpExportTests` (1): with `OTEL_EXPORTER_OTLP_ENDPOINT` set (HTTP/protobuf), a plain
    `HttpListener` acting as the collector receives `POST /v1/traces` with protobuf containing
    `QuotesApi` and `verify-password`.
- Coverage: `TelemetryServiceExtensions`, `QuotesApiTelemetry`, `AuthService`, `Program` 100%.
- Mutation checks (change made, the 4 tracing tests run, file restored), all caught:

  | # | Mutation | Failing tests |
  |---|---|---|
  | T1 | no `AddSource(QuotesApi)` | 3 (both verify-password tests, OTLP export) |
  | T2 | no EF Core instrumentation | Login_IsOneTrace… |
  | T3 | no ASP.NET Core instrumentation | all 4 |
  | T4 | OTLP exporter never added | WithAnOtlpEndpoint… |
  | T5 | no `user.id` tag | Login_IsOneTrace… |
  | T6 | `auth.password_valid` inverted | Login_IsOneTrace…, LoginWithUnknownEmail… |
  | T7 | dummy check (unknown email) not traced | LoginWithUnknownEmail…, WithAnOtlpEndpoint… |

## Test-only finding: EF Core spans across test hosts

OpenTelemetry's EF Core instrumentation listens to EF's process-wide `DiagnosticListener`.
In the test process, where many hosts start and stop, a SQL command can produce extra EF spans
nested under the first one, and in a parallel run the export test received other hosts' spans.
The fix:
- `TracingTests` and `OtlpExportTests` run in a non-parallel xUnit collection (`TracingCollection`);
- the span test checks that every EF span lies inside the request's tree, not an exact count.

Run on their own, the strict check ("every EF span is directly under the request") passed. A
production process has a single host and tracer provider.

## In Jaeger

A real login, run locally (`dotnet run`, Development, SQL Server container, Jaeger
`jaegertracing/jaeger:latest`), trace `7bfef5348118877ab5eef893727eb2af`: 365 ms, 4 spans, depth 2.
The EF SELECT took 13.9 ms, `verify-password` 247 ms (tags `user.id = 1`,
`auth.password_valid = true`), the EF INSERT 16.7 ms. In this single-host process each SQL command is
exactly one EF span. The Serilog line for the same request had the same TraceId.

![Jaeger: POST /api/auth/login with nested EF Core and verify-password spans](jaeger-login-trace.jpg)

## See it yourself

```powershell
docker run --rm -d --name jaeger -p 16686:16686 -p 4317:4317 jaegertracing/jaeger:latest
$env:OTEL_EXPORTER_OTLP_ENDPOINT = "http://localhost:4317"
dotnet run --project QuotesApi
```

Log in once, then open http://localhost:16686, service **QuotesApi**. The Aspire dashboard
(`mcr.microsoft.com/dotnet/aspire-dashboard`, UI on 18888, OTLP on 18889) works the same way.

## What would break this

- Sampling: everything is recorded (parent-based, always-on). Under real load you'd sample, and a
  customer's slow request might then have no trace.
- The EF Core instrumentation is a beta: names and tags can change in a minor update.
- `user.id` in traces is personal data in some jurisdictions; the trace backend's retention and
  access rules apply.
