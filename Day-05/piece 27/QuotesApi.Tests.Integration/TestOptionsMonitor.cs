using Microsoft.Extensions.Options;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// An IOptionsMonitor a test controls: Change(...) swaps the value and tells the listeners, like
/// the real one does when configuration is reloaded.
/// </summary>
public sealed class TestOptionsMonitor<T>(T initial) : IOptionsMonitor<T>
{
    private readonly List<Action<T, string?>> _listeners = [];

    public T CurrentValue { get; private set; } = initial;

    public T Get(string? name) => CurrentValue;

    public IDisposable? OnChange(Action<T, string?> listener)
    {
        _listeners.Add(listener);
        return null;
    }

    public void Change(T newValue)
    {
        CurrentValue = newValue;
        foreach (Action<T, string?> listener in _listeners)
            listener(newValue, null);
    }
}
