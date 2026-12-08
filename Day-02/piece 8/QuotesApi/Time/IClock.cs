namespace QuotesApi.Time;

/// <summary>
/// The current time, as a dependency. Code that needs "now" asks for an IClock in its
/// constructor instead of calling DateTime.UtcNow, so a test can pass a clock that always
/// returns the same instant and then assert exact timestamps.
/// </summary>
public interface IClock
{
    DateTimeOffset UtcNow { get; }
}
