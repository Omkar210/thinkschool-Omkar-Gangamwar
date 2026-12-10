using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace QuotesApi.Tests.Integration;

public sealed record CapturedLog(string Category, LogLevel Level, EventId EventId, string Message);

/// <summary>
/// Keeps every log entry the app writes, so a test can assert that an event was logged
/// (for example the refresh-token reuse security event).
/// </summary>
public sealed class CapturingLoggerProvider : ILoggerProvider
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => _entries;

    public ILogger CreateLogger(string categoryName) => new CapturingLogger(categoryName, _entries);

    public void Dispose()
    {
    }

    private sealed class CapturingLogger(string category, ConcurrentQueue<CapturedLog> entries) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            entries.Enqueue(new CapturedLog(category, logLevel, eventId, formatter(state, exception)));
        }
    }
}
