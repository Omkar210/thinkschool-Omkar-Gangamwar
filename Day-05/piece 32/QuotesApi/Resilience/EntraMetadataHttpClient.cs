using Microsoft.Extensions.Http.Resilience;
using Microsoft.Extensions.Options;
using Polly;
using Polly.CircuitBreaker;
using Polly.Retry;
using Polly.Timeout;

namespace QuotesApi.Resilience;

/// <summary>
/// The named HttpClient the Entra bearer handler uses to download Entra's metadata and signing
/// keys, wrapped in a Polly resilience pipeline (package Microsoft.Extensions.Http.Resilience).
///
/// This is the only outbound HTTP call the API makes, and it sits on the login path: if Entra is
/// slow or down and the keys are not cached yet, every request carrying an Entra token waits on
/// it. The pipeline decides how long and how often to try, and when to stop trying.
/// </summary>
public static class EntraMetadataHttpClient
{
    public const string Name = "entra-metadata";
    public const string LoggerCategory = "QuotesApi.Resilience.EntraMetadata";

    public static IServiceCollection AddEntraMetadataHttpClient(this IServiceCollection services)
    {
        services.AddOptions<EntraHttpResilienceOptions>()
            .BindConfiguration(EntraHttpResilienceOptions.SectionName)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddHttpClient(Name)
            // The bearer handler keeps this client for the life of the app, so the factory can't
            // recycle its connections. Closing pooled connections every 2 minutes lets the client
            // notice DNS changes (Entra moves between addresses) without the factory's help.
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(2) })
            .AddResilienceHandler("entra-metadata", ConfigurePipeline);

        return services;
    }

    /// <summary>
    /// Outermost first. A call goes through: total timeout -> retry -> circuit breaker -> attempt
    /// timeout -> the network. So the total timeout covers everything, each retry is a separate
    /// pass through the breaker (and is counted by it), and each try has its own time limit.
    /// </summary>
    private static void ConfigurePipeline(ResiliencePipelineBuilder<HttpResponseMessage> pipeline, ResilienceHandlerContext context)
    {
        EntraHttpResilienceOptions options = context.ServiceProvider.GetRequiredService<IOptions<EntraHttpResilienceOptions>>().Value;
        ILogger logger = context.ServiceProvider.GetRequiredService<ILoggerFactory>().CreateLogger(LoggerCategory);

        pipeline
            .AddTimeout(new HttpTimeoutStrategyOptions
            {
                Name = "entra-total-timeout",
                Timeout = options.TotalTimeout,
                OnTimeout = args => LogTimeout(logger, "whole call", args)
            })
            // No ShouldHandle on purpose: the default retries what can succeed next time
            // (connection errors, timeouts, 5xx, 408, 429) and nothing else (a 404 stays a 404).
            .AddRetry(new HttpRetryStrategyOptions
            {
                MaxRetryAttempts = options.RetryCount,
                Delay = options.RetryBaseDelay,
                BackoffType = DelayBackoffType.Exponential,
                UseJitter = true,
                OnRetry = args => LogRetry(logger, options.RetryCount, args)
            })
            .AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
            {
                FailureRatio = options.CircuitBreakerFailureRatio,
                SamplingDuration = options.CircuitBreakerSamplingDuration,
                MinimumThroughput = options.CircuitBreakerMinimumThroughput,
                BreakDuration = options.CircuitBreakerBreakDuration,
                OnOpened = args => LogCircuitOpened(logger, args),
                OnHalfOpened = _ => LogCircuitHalfOpened(logger),
                OnClosed = _ => LogCircuitClosed(logger)
            })
            .AddTimeout(new HttpTimeoutStrategyOptions
            {
                Name = "entra-attempt-timeout",
                Timeout = options.AttemptTimeout,
                OnTimeout = args => LogTimeout(logger, "single try", args)
            });
    }

    // Every retry is logged, with why it failed and how long it waits. The log names the status
    // or the exception type only: never the response body.
    private static ValueTask LogRetry(ILogger logger, int maxRetries, OnRetryArguments<HttpResponseMessage> args)
    {
        string reason = args.Outcome.Exception is not null
            ? args.Outcome.Exception.GetType().Name
            : $"HTTP {(int)args.Outcome.Result!.StatusCode}";

        logger.LogWarning(
            "Entra metadata request failed ({Reason}); retry {Retry} of {MaxRetries} in {DelayMs} ms",
            reason, args.AttemptNumber + 1, maxRetries, (int)args.RetryDelay.TotalMilliseconds);
        return ValueTask.CompletedTask;
    }

    private static ValueTask LogTimeout(ILogger logger, string scope, OnTimeoutArguments args)
    {
        logger.LogWarning("Entra metadata request timed out: {Scope} exceeded {TimeoutMs} ms", scope, (int)args.Timeout.TotalMilliseconds);
        return ValueTask.CompletedTask;
    }

    private static ValueTask LogCircuitOpened(ILogger logger, OnCircuitOpenedArguments<HttpResponseMessage> args)
    {
        logger.LogWarning(
            "Entra metadata circuit opened: calls fail immediately for {BreakSeconds} s (last failure: {Reason})",
            (int)args.BreakDuration.TotalSeconds,
            args.Outcome.Exception?.GetType().Name ?? $"HTTP {(int)args.Outcome.Result!.StatusCode}");
        return ValueTask.CompletedTask;
    }

    private static ValueTask LogCircuitHalfOpened(ILogger logger)
    {
        logger.LogInformation("Entra metadata circuit half-open: letting one trial call through");
        return ValueTask.CompletedTask;
    }

    private static ValueTask LogCircuitClosed(ILogger logger)
    {
        logger.LogInformation("Entra metadata circuit closed: Entra is answering again");
        return ValueTask.CompletedTask;
    }
}
