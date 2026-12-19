using System.Reflection;

namespace QuotesApi.Extensions;

/// <summary>
/// GET /health: "is this process up and serving?". Used as the container's liveness probe and by
/// a person checking they reached the right container.
///
/// It deliberately does NOT query the database. A liveness probe that fails when the database is
/// down makes the platform restart a perfectly good container, which does not fix the database.
/// (Startup already applies the migrations, so a container that is running did reach the database.)
/// </summary>
public static class HealthEndpointRouteBuilderExtensions
{
    public static IEndpointRouteBuilder MapHealthEndpoint(this IEndpointRouteBuilder app)
    {
        string version = GetVersion();

        app.MapGet("/health", () => Results.Ok(new HealthResponse("Healthy", "QuotesApi", version)))
            .AllowAnonymous(); // a probe has no token

        return app;
    }

    /// <summary>The version from QuotesApi.csproj (&lt;Version&gt;), the same number as the image tag.</summary>
    private static string GetVersion()
    {
        string? informational = typeof(Program).Assembly
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

        // The build may append "+<commit hash>"; keep only the version number.
        return informational?.Split('+')[0] ?? "unknown";
    }

    private sealed record HealthResponse(string Status, string Service, string Version);
}
