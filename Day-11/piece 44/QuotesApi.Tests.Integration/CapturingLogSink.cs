using System.Collections.Concurrent;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Events;

namespace QuotesApi.Tests.Integration;

/// <summary>One log event as the app's Serilog pipeline wrote it.</summary>
/// <param name="Category">The logger category (Serilog's SourceContext), e.g. "QuotesApi.Auth.AuthService".</param>
/// <param name="Properties">
/// The structured key-value pairs: the message template's named holes ({UserId}) plus enrichers
/// (TraceId from the LogContext). This is what a log search indexes.
/// </param>
public sealed record CapturedLog(
    string Category,
    LogLevel Level,
    EventId EventId,
    string Message,
    IReadOnlyDictionary<string, LogEventPropertyValue> Properties)
{
    /// <summary>The request's trace id, or null for a line written outside any request.</summary>
    public string? TraceId =>
        Properties.TryGetValue("TraceId", out LogEventPropertyValue? value) && value is ScalarValue { Value: string id }
            ? id
            : null;
}

/// <summary>
/// A Serilog sink that keeps every event the app writes, so a test can assert what was logged.
///
/// Register it with services.AddSingleton&lt;ILogEventSink&gt;(sink): Program.cs builds the logger
/// with ReadFrom.Services, which adds every ILogEventSink in DI. The sink sits after the real
/// minimum-level rules from appsettings, so it sees exactly what the console would show.
/// </summary>
public sealed class CapturingLogSink : ILogEventSink
{
    private readonly ConcurrentQueue<CapturedLog> _entries = new();

    public IReadOnlyCollection<CapturedLog> Entries => _entries;

    public void Emit(LogEvent logEvent)
    {
        string category = logEvent.Properties.TryGetValue("SourceContext", out LogEventPropertyValue? source)
                          && source is ScalarValue { Value: string name }
            ? name
            : "";

        _entries.Enqueue(new CapturedLog(
            category,
            ToLogLevel(logEvent.Level),
            ReadEventId(logEvent),
            logEvent.RenderMessage(CultureInfo.InvariantCulture),
            logEvent.Properties));
    }

    private static LogLevel ToLogLevel(LogEventLevel level) => level switch
    {
        LogEventLevel.Verbose => LogLevel.Trace,
        LogEventLevel.Debug => LogLevel.Debug,
        LogEventLevel.Information => LogLevel.Information,
        LogEventLevel.Warning => LogLevel.Warning,
        LogEventLevel.Error => LogLevel.Error,
        _ => LogLevel.Critical
    };

    // Serilog stores an ILogger EventId as a structured "EventId" property: { Id: 4001, Name: "..." }.
    private static EventId ReadEventId(LogEvent logEvent)
    {
        if (!logEvent.Properties.TryGetValue("EventId", out LogEventPropertyValue? value)
            || value is not StructureValue structure)
        {
            return default;
        }

        int id = 0;
        string? name = null;
        foreach (LogEventProperty property in structure.Properties)
        {
            if (property is { Name: "Id", Value: ScalarValue { Value: int number } })
                id = number;
            else if (property is { Name: "Name", Value: ScalarValue { Value: string text } })
                name = text;
        }

        return new EventId(id, name);
    }
}
