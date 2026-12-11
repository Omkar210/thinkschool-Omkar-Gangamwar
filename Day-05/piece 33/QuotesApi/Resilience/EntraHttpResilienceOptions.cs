using System.ComponentModel.DataAnnotations;

namespace QuotesApi.Resilience;

/// <summary>
/// How the API protects its one outbound call: downloading Entra ID's metadata and signing keys.
/// Bound from the "Resilience:EntraMetadata" section. Every value has a default that works, so
/// the section is normally absent; it exists so the numbers can be tuned without a rebuild.
/// A bad value stops the app at startup (ValidateOnStart), instead of failing on the first
/// request that needs Entra.
///
/// The [Range] limits are the ones Polly itself enforces; checking them here only moves the
/// failure from "first request" to "startup".
/// </summary>
public sealed class EntraHttpResilienceOptions
{
    public const string SectionName = "Resilience:EntraMetadata";

    // The TimeSpan limits are text because attributes can't hold a TimeSpan; "Invariant" makes
    // them parse the same on every machine.
    private const string OneMillisecond = "00:00:00.001";
    private const string HalfASecond = "00:00:00.500";
    private const string OneDay = "1.00:00:00";

    /// <summary>Retries after the first try, so 3 means up to 4 requests in total.</summary>
    [Range(1, 10)]
    public int RetryCount { get; set; } = 3;

    /// <summary>
    /// Wait before the first retry. It doubles each time (0.5 s, 1 s, 2 s) and gets random
    /// "jitter" so many instances that failed together don't all retry at the same moment.
    /// </summary>
    [Range(typeof(TimeSpan), "00:00:00", "00:01:00", ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public TimeSpan RetryBaseDelay { get; set; } = TimeSpan.FromMilliseconds(500);

    /// <summary>The circuit opens when at least this share (0.5 = 50%) of the calls in the window failed.</summary>
    [Range(0.01, 1.0)]
    public double CircuitBreakerFailureRatio { get; set; } = 0.5;

    /// <summary>The window the failure share is measured over.</summary>
    [Range(typeof(TimeSpan), HalfASecond, OneDay, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public TimeSpan CircuitBreakerSamplingDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Fewest calls in the window before the ratio counts. Without a minimum, one failure out of
    /// one call would be "100% failing". Four is one fully failed call (a try plus 3 retries):
    /// Entra is rarely called, so a larger number would never trip.
    /// </summary>
    [Range(2, 1000)]
    public int CircuitBreakerMinimumThroughput { get; set; } = 4;

    /// <summary>How long the circuit stays open (calls fail instantly) before it lets one trial call through.</summary>
    [Range(typeof(TimeSpan), HalfASecond, OneDay, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public TimeSpan CircuitBreakerBreakDuration { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>
    /// Limit for one try. Without it a server that accepts the connection and then never answers
    /// would use the whole total timeout on a single try, and nothing would ever be retried.
    /// </summary>
    [Range(typeof(TimeSpan), OneMillisecond, OneDay, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public TimeSpan AttemptTimeout { get; set; } = TimeSpan.FromSeconds(3);

    /// <summary>Limit for the whole call: first try, waits and retries together.</summary>
    [Range(typeof(TimeSpan), OneMillisecond, OneDay, ParseLimitsInInvariantCulture = true, ConvertValueInInvariantCulture = true)]
    public TimeSpan TotalTimeout { get; set; } = TimeSpan.FromSeconds(10);
}
