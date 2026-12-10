using Azure.Monitor.OpenTelemetry.AspNetCore;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QuotesApi.Telemetry;

namespace QuotesApi.Extensions;

public static class TelemetryServiceExtensions
{
    /// <summary>The standard OpenTelemetry setting for where to send traces, e.g. http://localhost:4317.</summary>
    public const string OtlpEndpointSetting = "OTEL_EXPORTER_OTLP_ENDPOINT";

    /// <summary>
    /// Where the App Insights connection string is read from (a Key Vault secret named
    /// "ApplicationInsights--ConnectionString", see KeyVaultConfigurationExtensions).
    /// </summary>
    public const string ConnectionStringSetting = "ApplicationInsights:ConnectionString";

    /// <summary>The setting the Azure SDKs and App Service use for the same thing.</summary>
    public const string ConnectionStringEnvironmentSetting = "APPLICATIONINSIGHTS_CONNECTION_STRING";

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

    /// <summary>
    /// Sends the app's traces, metrics and logs to Azure Application Insights, through the same
    /// OpenTelemetry pipeline as AddTracing (UseAzureMonitor adds an exporter, plus ASP.NET Core
    /// and HttpClient instrumentation; our EF Core instrumentation and our own spans use the same
    /// tracer provider, so they arrive too).
    ///
    /// Only when a connection string is configured: with none (local development, tests, CI) the
    /// app runs exactly as before. The connection string is never in the repository: it comes
    /// from Key Vault, or from the APPLICATIONINSIGHTS_CONNECTION_STRING environment variable.
    /// </summary>
    public static IServiceCollection AddAzureMonitorTelemetry(this IServiceCollection services, IConfiguration configuration)
    {
        string? connectionString = configuration[ConnectionStringSetting]
                                   ?? configuration[ConnectionStringEnvironmentSetting];

        if (!string.IsNullOrWhiteSpace(connectionString))
        {
            services.AddOpenTelemetry().UseAzureMonitor(options =>
            {
                options.ConnectionString = connectionString;

                // Export every log line. By default the distro drops logs it considers to belong to
                // an unsampled trace. Seen in a test: a request with no incoming traceparent (curl,
                // a browser) lost all its log lines in App Insights while its request and spans
                // arrived. This app's volume is small, so keep them all.
                options.EnableTraceBasedLogsSampler = false;
            });
        }

        return services;
    }
}
