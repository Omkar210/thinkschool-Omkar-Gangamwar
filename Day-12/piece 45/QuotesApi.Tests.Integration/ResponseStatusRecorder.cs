using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Records the status code the server set for the first request to the watched path.
/// When a client cancels, it never receives a response, so the test reads the status here,
/// on the server side, where it would also end up in the server's logs.
/// </summary>
public sealed class ResponseStatusRecorder : IStartupFilter
{
    private string? _method;
    private string? _path;

    private readonly TaskCompletionSource<int> _status =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    public Task<int> Status => _status.Task;

    /// <summary>Starts watching; requests before this call are ignored.</summary>
    public void Watch(string method, string path)
    {
        _method = method;
        _path = path;
    }

    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next)
    {
        return app =>
        {
            // Added before the app's own middleware, so it wraps the whole pipeline and sees
            // the final status, even if an exception escapes.
            app.Use(async (context, nextMiddleware) =>
            {
                try
                {
                    await nextMiddleware(context);
                }
                finally
                {
                    if (context.Request.Method == _method && context.Request.Path == _path)
                    {
                        _status.TrySetResult(context.Response.StatusCode);
                    }
                }
            });

            next(app);
        };
    }
}
