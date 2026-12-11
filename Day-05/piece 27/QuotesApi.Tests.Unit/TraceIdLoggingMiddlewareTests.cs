using System.Diagnostics;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using QuotesApi.Middleware;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The middleware called directly with a DefaultHttpContext and a "next" step that logs through a
/// real Serilog logger (FromLogContext, as in Program.cs) into a list. No web host.
/// </summary>
public class TraceIdLoggingMiddlewareTests
{
    [Fact]
    public async Task WithARequestActivity_UsesItsW3CTraceId_ForTraceIdentifierAndTheLogLines()
    {
        using var activity = new Activity("request").SetIdFormat(ActivityIdFormat.W3C).Start();
        var events = new List<LogEvent>();
        ILogger logger = CreateLogger(events);
        var context = new DefaultHttpContext { TraceIdentifier = "0HN-local:00000001" };

        await CreateMiddleware(logger).InvokeAsync(context);

        string w3cId = activity.TraceId.ToHexString();
        context.TraceIdentifier.Should().Be(w3cId);
        events.Should().ContainSingle().Which.Properties["TraceId"].Should().Be(new ScalarValue(w3cId));
    }

    [Fact]
    public async Task WithoutAnActivity_KeepsTraceIdentifier_AndTheIdIsGoneAfterTheRequest()
    {
        Activity.Current = null;
        var events = new List<LogEvent>();
        ILogger logger = CreateLogger(events);
        var context = new DefaultHttpContext { TraceIdentifier = "0HN-local:00000001" };

        await CreateMiddleware(logger).InvokeAsync(context);
        logger.Information("after the request");

        context.TraceIdentifier.Should().Be("0HN-local:00000001");
        events.Should().HaveCount(2);
        events[0].Properties["TraceId"].Should().Be(new ScalarValue("0HN-local:00000001"));
        // Popped when the request ended: a later line is not tagged with a finished request's id.
        events[1].Properties.Should().NotContainKey("TraceId");
    }

    private static TraceIdLoggingMiddleware CreateMiddleware(ILogger logger) =>
        new(async _ =>
        {
            // An await before logging: the id must survive into the continuation, as it does
            // when real handlers await the database.
            await Task.Yield();
            logger.Information("inside the request");
        });

    private static ILogger CreateLogger(List<LogEvent> events) =>
        new LoggerConfiguration()
            .Enrich.FromLogContext()
            .WriteTo.Sink(new ListSink(events))
            .CreateLogger();

    private sealed class ListSink(List<LogEvent> events) : ILogEventSink
    {
        public void Emit(LogEvent logEvent) => events.Add(logEvent);
    }
}
