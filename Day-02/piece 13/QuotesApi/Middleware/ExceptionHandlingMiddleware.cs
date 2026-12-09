using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Domain;

namespace QuotesApi.Middleware;

public class ExceptionHandlingMiddleware(
    RequestDelegate next,
    ILogger<ExceptionHandlingMiddleware> logger)
{
    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await next(context);
        }
        catch (DomainException ex) when (!context.Response.HasStarted)
        {
            // An aggregate refused an operation that would break one of its rules. This is the
            // client's input, not a server fault: 400, logged at Information, not Error.
            logger.LogInformation(
                "Domain rule rejected {Method} {Path}: {Field} - {Message}",
                context.Request.Method,
                context.Request.Path,
                ex.Field,
                ex.Message);

            var problem = new ValidationProblemDetails(
                new Dictionary<string, string[]> { [ex.Field] = [ex.Message] })
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Status = StatusCodes.Status400BadRequest,
                Instance = context.Request.Path
            };

            await WriteProblemAsync(context, problem, StatusCodes.Status400BadRequest);
        }
        catch (BadHttpRequestException ex) when (!context.Response.HasStarted)
        {
            // In Development, ASP.NET Core throws this (carrying status 400) for a body it cannot
            // read, e.g. malformed JSON. It is a client error; before this catch it became a 500.
            logger.LogInformation(
                "Bad request for {Method} {Path}: {Message}",
                context.Request.Method,
                context.Request.Path,
                ex.Message);

            var problem = new ProblemDetails
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.1",
                Status = ex.StatusCode,
                Title = "The request could not be read.",
                Detail = "Check that the body is valid JSON with the expected fields.",
                Instance = context.Request.Path
            };

            await WriteProblemAsync(context, problem, ex.StatusCode);
        }
        catch (DbUpdateConcurrencyException ex) when (!context.Response.HasStarted)
        {
            // Someone else changed the same collection between our read and our save. Nothing
            // was saved, so the client can safely retry.
            logger.LogWarning(
                ex,
                "Concurrency conflict for {Method} {Path}",
                context.Request.Method,
                context.Request.Path);

            var problem = new ProblemDetails
            {
                Type = "https://tools.ietf.org/html/rfc9110#section-15.5.10",
                Status = StatusCodes.Status409Conflict,
                Title = "The resource was changed by another request.",
                Detail = "Reload it and try again.",
                Instance = context.Request.Path
            };

            await WriteProblemAsync(context, problem, StatusCodes.Status409Conflict);
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            // The client disconnected, and the request's CancellationToken stopped the work
            // (EF, Task.Delay, HttpClient all throw OperationCanceledException). This is not a
            // server fault, so no 500 and no Error log. Nobody is listening for a body, so we
            // only set 499 "Client Closed Request" for the server's logs and metrics.
            // The `when` filter matters: a cancellation the client did NOT cause (for example
            // our own timeout) still falls through to the 500 handler below.
            logger.LogInformation(
                "Client closed the request {Method} {Path} before it completed",
                context.Request.Method,
                context.Request.Path);

            if (!context.Response.HasStarted)
            {
                context.Response.StatusCode = StatusCodes.Status499ClientClosedRequest;
            }
        }
        catch(Exception ex)
        {
            logger.LogError(
                ex,
                "Unhandled Exception for {Method} = {Path}",
                context.Request.Method,
                context.Request.Path
            );

            if (context.Response.HasStarted)
                throw;

            context.Response.Clear();
            context.Response.StatusCode = StatusCodes.Status500InternalServerError;

            var problem = new ProblemDetails
            {
                Status = 500,
                Title = "An unexpected error occurred!",
                Detail = "Please try again later or contact support if the problem persists.",
                Instance = context.Request.Path
            };

            problem.Extensions["traceId"] = context.TraceIdentifier;

            context.Response.ContentType = "application/problem+json";

            await context.Response.WriteAsJsonAsync(problem, cancellationToken: context.RequestAborted);
        }
    }

    private static async Task WriteProblemAsync(HttpContext context, ProblemDetails problem, int statusCode)
    {
        problem.Extensions["traceId"] = context.TraceIdentifier;

        context.Response.Clear();
        context.Response.StatusCode = statusCode;

        // problem.GetType(), not ProblemDetails: otherwise the serializer uses the declared type
        // and silently drops the "errors" dictionary of a ValidationProblemDetails.
        await context.Response.WriteAsJsonAsync(
            problem,
            problem.GetType(),
            options: null,
            contentType: "application/problem+json",
            cancellationToken: context.RequestAborted);
    }
}