using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// A clock the test controls: it returns whatever time it was given, until the test moves it.
/// </summary>
public sealed class FakeClock(DateTimeOffset start) : IClock
{
    public DateTimeOffset UtcNow { get; private set; } = start;

    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}
