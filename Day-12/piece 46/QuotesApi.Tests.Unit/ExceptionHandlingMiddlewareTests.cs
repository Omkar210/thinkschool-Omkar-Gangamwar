using System.Text.Json;
using FluentAssertions;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using QuotesApi.Domain;
using QuotesApi.Middleware;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The middleware that turns exceptions into HTTP answers, called directly with a
/// DefaultHttpContext and a "next" step that throws. No web host.
/// (Whether it is registered first in the pipeline is wiring: the integration tests cover that.)
/// </summary>
public class ExceptionHandlingMiddlewareTests
{
    [Fact]
    public async Task InvokeAsync_NextSucceeds_LeavesTheResponseAlone()
    {
        var middleware = new ExceptionHandlingMiddleware(
            next: context => { context.Response.StatusCode = StatusCodes.Status201Created; return Task.CompletedTask; },
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status201Created);
    }

    [Fact]
    public async Task InvokeAsync_DomainRuleBroken_Returns400WithTheFieldError()
    {
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new DomainException("name", "Name is required."),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        context.Response.ContentType.Should().StartWith("application/problem+json");
        JsonElement body = ReadBody(context);
        body.GetProperty("errors").GetProperty("name")[0].GetString().Should().Be("Name is required.");
    }

    [Fact]
    public async Task InvokeAsync_UnreadableBody_ReturnsTheRequestsOwnStatus()
    {
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new BadHttpRequestException("bad json", StatusCodes.Status400BadRequest),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status400BadRequest);
        ReadBody(context).GetProperty("title").GetString().Should().Be("The request could not be read.");
    }

    [Fact]
    public async Task InvokeAsync_ConcurrentUpdate_Returns409()
    {
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new DbUpdateConcurrencyException("row changed"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status409Conflict);
    }

    [Fact]
    public async Task InvokeAsync_ClientDisconnected_Sets499AndLogsInformationNotError()
    {
        ILogger<ExceptionHandlingMiddleware> logger = Substitute.For<ILogger<ExceptionHandlingMiddleware>>();
        using var aborted = new CancellationTokenSource();
        aborted.Cancel();
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new OperationCanceledException(aborted.Token),
            logger);
        DefaultHttpContext context = NewContext();
        context.RequestAborted = aborted.Token;

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status499ClientClosedRequest);
        context.Response.Body.Length.Should().Be(0); // nobody is listening: no body
        logger.ReceivedCalls()
            .Where(call => call.GetMethodInfo().Name == nameof(ILogger.Log))
            .Select(call => (LogLevel)call.GetArguments()[0]!)
            .Should().Equal(LogLevel.Information);
    }

    [Fact]
    public async Task InvokeAsync_CancellationTheClientDidNotCause_Returns500()
    {
        // e.g. our own timeout: the `when` filter must NOT treat it as a client disconnect.
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new OperationCanceledException(),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
    }

    [Fact]
    public async Task InvokeAsync_UnexpectedException_Returns500WithoutLeakingTheMessage()
    {
        var middleware = new ExceptionHandlingMiddleware(
            next: _ => throw new InvalidOperationException("connection string Password=hunter2"),
            NullLogger<ExceptionHandlingMiddleware>.Instance);
        DefaultHttpContext context = NewContext();
        context.TraceIdentifier = "trace-123";

        await middleware.InvokeAsync(context);

        context.Response.StatusCode.Should().Be(StatusCodes.Status500InternalServerError);
        string body = ReadBodyText(context);
        body.Should().NotContain("hunter2");
        JsonDocument.Parse(body).RootElement.GetProperty("traceId").GetString().Should().Be("trace-123");
    }

    private static DefaultHttpContext NewContext()
    {
        var context = new DefaultHttpContext();
        context.Request.Method = "POST";
        context.Request.Path = "/api/test";
        context.Response.Body = new MemoryStream();
        return context;
    }

    private static string ReadBodyText(DefaultHttpContext context)
    {
        context.Response.Body.Position = 0;
        return new StreamReader(context.Response.Body).ReadToEnd();
    }

    private static JsonElement ReadBody(DefaultHttpContext context) => JsonDocument.Parse(ReadBodyText(context)).RootElement;
}
