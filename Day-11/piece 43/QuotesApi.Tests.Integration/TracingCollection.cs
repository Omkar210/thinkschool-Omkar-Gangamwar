namespace QuotesApi.Tests.Integration;

/// <summary>
/// Tests that count spans run alone: xUnit runs a collection with DisableParallelization after
/// all parallel tests have finished, one test at a time.
///
/// Why: OpenTelemetry's EF Core instrumentation listens to EF's process-wide DiagnosticListener.
/// Every live host's tracer provider therefore makes its own span for every SQL command in the
/// process, including other hosts' commands. With several test hosts alive at once, one SELECT
/// becomes several nested EF spans, and the OTLP export test received other hosts' spans.
/// Running alone fixes the export test. Even alone, a few extra nested EF spans still appear
/// (subscriptions left behind by earlier, disposed hosts), so TracingTests checks that every EF
/// span is inside the request's tree rather than an exact count. A real process has one host.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TracingCollection
{
    public const string Name = "Tracing (runs alone)";
}
