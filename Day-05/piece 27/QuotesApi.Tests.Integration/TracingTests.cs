using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using Microsoft.Extensions.DependencyInjection;
using OpenTelemetry.Trace;
using QuotesApi.Time;
using Serilog.Core;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The traces the real OpenTelemetry configuration records for a request:
///   - one server span per request, continuing the caller's W3C trace,
///   - an EF Core span per database command and our own "verify-password" span, nested under it,
///   - the same TraceId on the request's log lines (Serilog) as on its spans.
/// </summary>
[Collection(TracingCollection.Name)]
public sealed class TracingTests : IDisposable
{
    private const string Email = "omkar@example.com";
    private const string Password = "correct horse battery staple";

    private readonly CapturingSpanProcessor _spans = new();
    private readonly CapturingLogSink _logs = new();
    private readonly QuotesApiFactory _factory;

    public TracingTests()
    {
        _factory = new QuotesApiFactory(new SystemClock(), services =>
        {
            services.ConfigureOpenTelemetryTracerProvider(tracing => tracing.AddProcessor(_spans));
            services.AddSingleton<ILogEventSink>(_logs);
        });
    }

    public void Dispose() => _factory.Dispose();

    [Fact]
    public async Task Login_IsOneTrace_ServerSpanWithEfCoreAndVerifyPasswordSpansNestedUnderIt()
    {
        await _factory.CreateUserAsync(Email, Password);
        (ActivityTraceId traceId, ActivitySpanId callerSpanId) = NewCallerContext();

        HttpResponseMessage response = await LoginAsync(traceId, callerSpanId, Password);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        IReadOnlyList<Activity> spans = await _spans.WaitForServerSpanAsync(traceId);

        // The request continues the caller's trace: its server span's parent is the caller's span.
        Activity server = Assert.Single(spans, span => span.Kind == ActivityKind.Server);
        Assert.Equal(callerSpanId, server.ParentSpanId);
        Assert.Equal("/api/auth/login", server.GetTagItem("http.route"));
        Assert.Equal(200, server.GetTagItem("http.response.status_code"));

        // EF Core: the user lookup (SELECT) and saving the refresh token (INSERT), each a client
        // span under the request.
        Activity[] database = spans.Where(span => span.Source.Name == EfCoreSourceName).ToArray();
        Assert.All(database, span => Assert.Equal(ActivityKind.Client, span.Kind));
        Assert.True(
            database.Count(span => span.ParentSpanId == server.SpanId) >= 2,
            "expected the SELECT and the INSERT as EF Core spans directly under the request");
        // In this test process an EF command can also appear as an extra EF span nested under its
        // first one (EF Core instrumentation subscribes process-wide, and earlier test hosts left
        // their subscription behind; see TracingCollection). Whatever the count, every EF span
        // must belong to this request's tree: its parent is the request or another EF span.
        HashSet<ActivitySpanId> efSpanIds = database.Select(span => span.SpanId).ToHashSet();
        Assert.All(database, span => Assert.True(
            span.ParentSpanId == server.SpanId || efSpanIds.Contains(span.ParentSpanId),
            $"EF span {span.SpanId} is outside the request's tree"));

        // Our own span for the BCrypt check, which no automatic instrumentation can see.
        Activity verify = Assert.Single(spans, span => span.OperationName == "verify-password");
        Assert.Equal("QuotesApi", verify.Source.Name);
        Assert.Equal(server.SpanId, verify.ParentSpanId);
        Assert.IsType<int>(verify.GetTagItem("user.id"));
        Assert.Equal(true, verify.GetTagItem("auth.password_valid"));
    }

    [Fact]
    public async Task Login_LogLinesCarryTheSameTraceIdAsTheSpans()
    {
        // "Logs and traces correlate automatically": Serilog's TraceId comes from the same Activity
        // that OpenTelemetry records, so a TraceId found in a log search opens the trace.
        await _factory.CreateUserAsync(Email, Password);
        (ActivityTraceId traceId, ActivitySpanId callerSpanId) = NewCallerContext();

        await LoginAsync(traceId, callerSpanId, Password);
        await _spans.WaitForServerSpanAsync(traceId);

        CapturedLog loggedIn = Assert.Single(_logs.Entries, e => e.Message.Contains("logged in"));
        Assert.Equal(traceId.ToHexString(), loggedIn.TraceId);
    }

    [Fact]
    public async Task LoginWithUnknownEmail_VerifyPasswordSpanHasNoUserAndNoEmail()
    {
        (ActivityTraceId traceId, ActivitySpanId callerSpanId) = NewCallerContext();

        HttpResponseMessage response = await LoginAsync(traceId, callerSpanId, Password);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        IReadOnlyList<Activity> spans = await _spans.WaitForServerSpanAsync(traceId);

        // The dummy-hash check still runs (equal timing) and is traced, without a user id.
        Activity verify = Assert.Single(spans, span => span.OperationName == "verify-password");
        Assert.Null(verify.GetTagItem("user.id"));
        Assert.Equal(false, verify.GetTagItem("auth.password_valid"));

        // Traces leave the process (Jaeger, App Insights): the email the caller typed must not be
        // in any tag of any span.
        Assert.DoesNotContain(
            spans.SelectMany(span => span.TagObjects),
            tag => tag.Value?.ToString()?.Contains(Email, StringComparison.OrdinalIgnoreCase) == true);
    }

    private const string EfCoreSourceName = "OpenTelemetry.Instrumentation.EntityFrameworkCore";

    private static (ActivityTraceId TraceId, ActivitySpanId SpanId) NewCallerContext() =>
        (ActivityTraceId.CreateRandom(), ActivitySpanId.CreateRandom());

    private async Task<HttpResponseMessage> LoginAsync(ActivityTraceId traceId, ActivitySpanId callerSpanId, string password)
    {
        // W3C trace context: version-traceid-parentspanid-flags (01 = sampled). This is what an
        // instrumented caller (a SPA, another service) sends.
        var request = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = Email, password })
        };
        request.Headers.Add("traceparent", $"00-{traceId.ToHexString()}-{callerSpanId.ToHexString()}-01");

        return await _factory.CreateClient().SendAsync(request);
    }
}
