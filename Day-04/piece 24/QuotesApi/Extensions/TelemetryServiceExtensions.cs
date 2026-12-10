using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuotesApi.Telemetry;

namespace QuotesApi.Extensions;

public static class TelemetryServiceExtensions
{
    /// <summary>The standard OpenTelemetry setting for where to send traces, e.g. http://localhost:4317.</summary>
    public const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>
    /// OpenTelemetry tracing. Every request becomes a trace: a server span from ASP.NET Core, with
    /// a child span per EF Core command, per outbound HttpClient call (e.g. the Entra metadata
    /// download) and per QuotesApiTelemetry span.
    ///
    /// The request's span is the same Activity whose TraceId TraceIdLoggingMiddleware puts on the
    /// Serilog log lines, so logs and traces share one id without any extra code.
    /// </summary>
    public static IServiceCollection AddTracing(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOpenTelemetry()
            // service.name: how Jaeger / App Insights label this app's spans.
            .ConfigureResource(resource => resource.AddService(QuotesApiTelemetry.ServiceName))
            .WithTracing(tracing =>
            {
                tracing
                    .AddSource(QuotesApiTelemetry.ActivitySource.Name)
                    .AddAspNetCoreInstrumentation()
                    .AddEntityFrameworkCoreInstrumentation()
                    .AddHttpClientInstrumentation();

                // Export only where a collector is configured. The OTLP exporter reads the same
                // setting (env var OTEL_EXPORTER_OTLP_ENDPOINT); without one it would retry
                // localhost:4317 forever and fill the logs with export errors (tests, a machine
                // without Jaeger). Spans are still created either way, so TraceIds still exist.
                if (!string.IsNullOrWhiteSpace(configuration[OtlpEndpointSetting]))
                {
                    tracing.AddOtlpExporter();
                }
            });

        return services;
    }
}
