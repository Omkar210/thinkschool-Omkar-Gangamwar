using System.Diagnostics;

namespace QuotesApi.Telemetry;

/// <summary>
/// The app's own tracing source, for work that no automatic instrumentation sees (CPU work like
/// password hashing; ASP.NET Core, EF Core and HttpClient trace themselves).
///
/// ActivitySource is .NET's built-in tracing API (System.Diagnostics): StartActivity creates a
/// span, and OpenTelemetry records it only because TelemetryServiceExtensions registers this
/// source by name (AddSource). With no listener, StartActivity returns null and costs almost
/// nothing, hence the "activity?." calls.
///
/// Static and created once: an ActivitySource lives as long as the process, like a logger
/// category. (Python comparison: tracer = trace.get_tracer("QuotesApi").)
/// </summary>
public static class QuotesApiTelemetry
{
    public const string ServiceName = "QuotesApi";

    public static readonly ActivitySource ActivitySource = new(ServiceName);
}
