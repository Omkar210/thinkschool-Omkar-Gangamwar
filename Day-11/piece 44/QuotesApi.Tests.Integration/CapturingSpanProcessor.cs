using System.Collections.Concurrent;
using System.Diagnostics;
using OpenTelemetry;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Keeps every span the app's OpenTelemetry tracer provider finishes, so a test can assert on the
/// trace a request produced. Added with services.ConfigureOpenTelemetryTracerProvider(b =>
/// b.AddProcessor(processor)), so it sees exactly the spans the real configuration records (the
/// same ones an exporter would send to Jaeger).
///
/// Spans are matched by TraceId: activity listeners are process-wide, so with test hosts running
/// in parallel this processor also sees other tests' spans. A test sends its own "traceparent"
/// header and only looks at spans with that trace id.
/// </summary>
public sealed class CapturingSpanProcessor : BaseProcessor<Activity>
{
    private readonly ConcurrentQueue<Activity> _spans = new();

    public override void OnEnd(Activity data) => _spans.Enqueue(data);

    public IReadOnlyList<Activity> SpansOf(ActivityTraceId traceId) =>
        _spans.Where(span => span.TraceId == traceId).ToList();

    /// <summary>
    /// The server span ends just after the response is sent, so the client can see the response
    /// a moment before the span is recorded. Waits (briefly) until it is there.
    /// </summary>
    public async Task<IReadOnlyList<Activity>> WaitForServerSpanAsync(ActivityTraceId traceId)
    {
        for (int attempt = 0; attempt < 50; attempt++)
        {
            IReadOnlyList<Activity> spans = SpansOf(traceId);
            if (spans.Any(span => span.Kind == ActivityKind.Server))
                return spans;

            await Task.Delay(100);
        }

        throw new TimeoutException($"No server span was recorded for trace {traceId}.");
    }
}
