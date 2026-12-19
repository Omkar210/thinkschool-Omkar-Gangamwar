namespace QuotesApi.Time;

/// <summary>
/// Production clock: the real system time. It holds no state, so one shared instance
/// (singleton) is safe for every request on every thread.
/// </summary>
public sealed class SystemClock : IClock
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
