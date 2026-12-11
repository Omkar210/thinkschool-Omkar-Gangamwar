using System.Diagnostics;
using Serilog.Context;

namespace QuotesApi.Middleware;

/// <summary>
/// Puts the request's trace id on every log line written while the request is handled, so all
/// lines of one request can be found with one search (TraceId = "...").
///
/// Which id: ASP.NET Core starts an Activity per request with a W3C trace id (32 hex characters).
/// It is the id OpenTelemetry and Application Insights use (operation_Id), and it continues a
/// caller's id when the request carries a "traceparent" header. The default
/// HttpContext.TraceIdentifier is a different, server-local value ("0HN...:00000001"). We copy
/// the W3C id into TraceIdentifier, so the "traceId" a client sees in an error response
/// (ExceptionHandlingMiddleware) is the same id that is on the log lines.
/// </summary>
public sealed class TraceIdLoggingMiddleware(RequestDelegate next)
{
    public const string PropertyName = "TraceId";

    public async Task InvokeAsync(HttpContext context)
    {
        Activity? activity = Activity.Current;
        if (activity is not null)
        {
            context.TraceIdentifier = activity.TraceId.ToHexString();
        }

        // LogContext is "ambient" (AsyncLocal, like Python's contextvars): everything logged by
        // code awaited inside this block gets the property, without passing it around. It must
        // stay pushed until the rest of the pipeline has finished, hence async/await here rather
        // than returning next()'s Task from inside the using block.
        using (LogContext.PushProperty(PropertyName, context.TraceIdentifier))
        {
            await next(context);
        }
    }
}
