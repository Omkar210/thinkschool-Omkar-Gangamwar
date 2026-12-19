using System.Net;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Polly.CircuitBreaker;
using Polly.Timeout;
using QuotesApi.Resilience;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// The resilience pipeline around the one outbound call the API makes (downloading Entra's
/// metadata and signing keys). The real HttpClient from IHttpClientFactory is used, with the real
/// pipeline; only the network at the bottom is replaced by a scripted handler, so no test calls
/// the internet and each one decides exactly how "Entra" misbehaves.
///
/// Timings are shrunk through configuration (milliseconds instead of seconds) so the suite stays
/// fast; the numbers that matter in production are pinned by DefaultOptions_MatchTheAssignment.
/// </summary>
public class EntraMetadataResilienceTests
{
    private static readonly Uri MetadataUrl = new("https://login.microsoftonline.com/tenant/v2.0/.well-known/openid-configuration");

    // ---- Retry ----

    [Fact]
    public async Task TransientFailure_IsRetried_UntilItSucceeds_AndEveryRetryIsLogged()
    {
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.BadGateway), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra);

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        entra.Calls.Should().Be(3);
        host.Logs.Warnings.Should().HaveCount(2);
        host.Logs.Warnings[0].Should().Contain("retry 1 of 3").And.Contain("503");
        host.Logs.Warnings[1].Should().Contain("retry 2 of 3").And.Contain("502");
    }

    [Fact]
    public async Task PersistentFailure_GivesUpAfterThreeRetries_AndTheFailureIsReturned_NotHidden()
    {
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable));
        using TestHost host = TestHost.Create(entra, ("CircuitBreakerMinimumThroughput", "100"));

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        // 1 first try + 3 retries. The caller still sees the 503 and can fail the request:
        // the pipeline never turns a failure into a fake success.
        entra.Calls.Should().Be(4);
        response.StatusCode.Should().Be(HttpStatusCode.ServiceUnavailable);
        host.Logs.Warnings.Should().HaveCount(3);
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.BadRequest)]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task ClientError_IsNotRetried(HttpStatusCode status)
    {
        // A 404 will be a 404 the next time too. Retrying it would only add load.
        var entra = new ScriptedEntra(Respond(status));
        using TestHost host = TestHost.Create(entra);

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        response.StatusCode.Should().Be(status);
        entra.Calls.Should().Be(1);
        host.Logs.Warnings.Should().BeEmpty();
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.BadGateway)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.GatewayTimeout)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task StatusThatCanSucceedNextTime_IsRetried(HttpStatusCode status)
    {
        var entra = new ScriptedEntra(Respond(status), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra);

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        entra.Calls.Should().Be(2);
    }

    [Fact]
    public async Task ConnectionFailure_IsRetried()
    {
        var entra = new ScriptedEntra(
            _ => throw new HttpRequestException("connection reset"),
            Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra);

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        entra.Calls.Should().Be(2);
        host.Logs.Warnings.Should().ContainSingle().Which.Should().Contain("HttpRequestException");
    }

    [Fact]
    public async Task RetryDelay_IsApplied_BetweenRetries()
    {
        // Base delay 100 ms, three retries. Polly randomises each wait ("jitter"), so the total
        // is not exact; across runs it came out between about 0.4 and 1.1 s. The floor only
        // proves the waits happen (without them, the four calls would finish in a few ms). That
        // the waits GROW (exponential back-off) is a setting, not something timing can prove.
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable));
        using TestHost host = TestHost.Create(entra, ("RetryBaseDelay", "00:00:00.100"), ("CircuitBreakerMinimumThroughput", "100"));
        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        await host.Client.GetAsync(MetadataUrl);

        stopwatch.Elapsed.Should().BeGreaterThan(TimeSpan.FromMilliseconds(200));
    }

    // ---- Timeouts ----

    [Fact]
    public async Task HangingAttempt_TimesOut_IsRetried_AndTheTimeoutIsLogged()
    {
        var entra = new ScriptedEntra(Hang, Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra, ("AttemptTimeout", "00:00:00.200"));

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl);

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        entra.Calls.Should().Be(2);
        host.Logs.Warnings.Should().Contain(w => w.Contains("timed out"));
    }

    [Fact]
    public async Task TotalTimeout_StopsTheRetries_AndThrows()
    {
        // Every attempt hangs. Each would time out at 300 ms, but the whole call, retries
        // included, is capped at 700 ms: the call ends early instead of using all 10 retries.
        var entra = new ScriptedEntra(Hang);
        using TestHost host = TestHost.Create(entra,
            ("RetryCount", "10"),
            ("AttemptTimeout", "00:00:00.300"),
            ("TotalTimeout", "00:00:00.700"),
            ("CircuitBreakerMinimumThroughput", "100"));

        Func<Task> call = () => host.Client.GetAsync(MetadataUrl);

        await call.Should().ThrowAsync<TimeoutRejectedException>();
        entra.Calls.Should().BeInRange(2, 4);
        host.Logs.Warnings.Should().Contain(w => w.Contains("timed out"));
    }

    // ---- Circuit breaker ----

    [Fact]
    public async Task AfterRepeatedFailures_TheCircuitOpens_AndLaterCallsFailFastWithoutCallingEntra()
    {
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable));
        using TestHost host = TestHost.Create(entra);

        // First call: 4 failed attempts (1 + 3 retries) reach the minimum of 4 at a 100% failure
        // ratio, so the circuit opens.
        await host.Client.GetAsync(MetadataUrl);
        int callsBeforeSecondRequest = entra.Calls;

        Func<Task> secondCall = () => host.Client.GetAsync(MetadataUrl);

        await secondCall.Should().ThrowAsync<BrokenCircuitException>();
        entra.Calls.Should().Be(callsBeforeSecondRequest, "an open circuit must not reach Entra");
        host.Logs.Warnings.Should().Contain(w => w.Contains("circuit opened"));
    }

    [Fact]
    public async Task CircuitCloses_AgainAfterTheBreakDuration_WhenEntraHasRecovered()
    {
        var entra = new ScriptedEntra(
            Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra, ("CircuitBreakerBreakDuration", "00:00:00.500"));
        await host.Client.GetAsync(MetadataUrl); // opens the circuit
        await Task.Delay(TimeSpan.FromMilliseconds(700));

        HttpResponseMessage response = await host.Client.GetAsync(MetadataUrl); // the trial call

        response.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Logs.Informations.Should().Contain(i => i.Contains("circuit closed"));
    }

    [Fact]
    public async Task FewFailures_DoNotOpenTheCircuit()
    {
        // 50% failure rate but only 2 calls in the window: below the minimum, so it stays closed.
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra);

        await host.Client.GetAsync(MetadataUrl);
        HttpResponseMessage second = await host.Client.GetAsync(MetadataUrl);

        second.StatusCode.Should().Be(HttpStatusCode.OK);
        host.Logs.Warnings.Should().NotContain(w => w.Contains("circuit opened"));
    }

    [Fact]
    public async Task HalfOfTheCallsFailing_OpensTheCircuit_AtTheDefaultRatioOfFiftyPercent()
    {
        // One retry, so a fully failed call is 2 outcomes. Outcomes: ok, ok, fail, fail = 2 of 4
        // failed (50%), which reaches the minimum of 4 calls at the 50% ratio.
        var entra = new ScriptedEntra(Respond(HttpStatusCode.OK), Respond(HttpStatusCode.OK),
            Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra, ("RetryCount", "1"));
        await host.Client.GetAsync(MetadataUrl);
        await host.Client.GetAsync(MetadataUrl);
        await host.Client.GetAsync(MetadataUrl);

        Func<Task> fourthCall = () => host.Client.GetAsync(MetadataUrl);

        await fourthCall.Should().ThrowAsync<BrokenCircuitException>();
    }

    [Fact]
    public async Task HalfOfTheCallsFailing_KeepsTheCircuitClosed_WhenTheConfiguredRatioIsHigher()
    {
        // The same traffic as above, but the circuit only opens at 75% failures.
        var entra = new ScriptedEntra(Respond(HttpStatusCode.OK), Respond(HttpStatusCode.OK),
            Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra, ("RetryCount", "1"), ("CircuitBreakerFailureRatio", "0.75"));
        await host.Client.GetAsync(MetadataUrl);
        await host.Client.GetAsync(MetadataUrl);
        await host.Client.GetAsync(MetadataUrl);

        HttpResponseMessage fourth = await host.Client.GetAsync(MetadataUrl);

        fourth.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    [Fact]
    public async Task FailuresOlderThanTheSamplingWindow_AreForgotten()
    {
        // Window of 0.5 s. Two failures, then a pause longer than the window, then two more.
        // Counted together they would be 4 failures (circuit opens); the old ones have expired,
        // so only 2 outcomes are in the window, below the minimum of 4: still closed.
        var entra = new ScriptedEntra(Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable),
            Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.ServiceUnavailable), Respond(HttpStatusCode.OK));
        using TestHost host = TestHost.Create(entra, ("RetryCount", "1"), ("CircuitBreakerSamplingDuration", "00:00:00.500"));
        await host.Client.GetAsync(MetadataUrl);
        await Task.Delay(TimeSpan.FromMilliseconds(800));
        await host.Client.GetAsync(MetadataUrl);

        HttpResponseMessage third = await host.Client.GetAsync(MetadataUrl);

        third.StatusCode.Should().Be(HttpStatusCode.OK);
    }

    // ---- Settings ----

    [Fact]
    public void DefaultOptions_MatchTheAssignment()
    {
        var options = new EntraHttpResilienceOptions();

        options.RetryCount.Should().Be(3);
        options.CircuitBreakerFailureRatio.Should().Be(0.5);
        options.CircuitBreakerSamplingDuration.Should().Be(TimeSpan.FromSeconds(30));
        options.TotalTimeout.Should().Be(TimeSpan.FromSeconds(10));
    }

    [Theory]
    [InlineData("RetryCount", "-1")]
    [InlineData("RetryCount", "11")]
    [InlineData("CircuitBreakerFailureRatio", "0")]
    [InlineData("CircuitBreakerFailureRatio", "1.5")]
    [InlineData("CircuitBreakerMinimumThroughput", "1")]
    [InlineData("AttemptTimeout", "00:00:00")]
    [InlineData("TotalTimeout", "00:00:00")]
    [InlineData("CircuitBreakerBreakDuration", "00:00:00.100")]
    public void InvalidSetting_IsRejected_WithTheSettingNamed(string setting, string value)
    {
        using TestHost host = TestHost.Create(new ScriptedEntra(Respond(HttpStatusCode.OK)), (setting, value));

        Action read = () => _ = host.Services.GetRequiredService<IOptions<EntraHttpResilienceOptions>>().Value;

        read.Should().Throw<OptionsValidationException>().WithMessage($"*{setting}*");
    }

    // ---- Test helpers ----

    private static Func<CancellationToken, Task<HttpResponseMessage>> Respond(HttpStatusCode status) =>
        _ => Task.FromResult(new HttpResponseMessage(status));

    /// <summary>A server that never answers: waits until the caller's token is cancelled (by a timeout).</summary>
    private static async Task<HttpResponseMessage> Hang(CancellationToken cancellationToken)
    {
        await Task.Delay(Timeout.Infinite, cancellationToken);
        throw new InvalidOperationException("unreachable");
    }

    /// <summary>
    /// Replaces the network under the real pipeline. Each call takes the next scripted step; when
    /// the script runs out the last step repeats (so "always 503" is a script of one).
    /// </summary>
    private sealed class ScriptedEntra : HttpMessageHandler
    {
        private readonly Func<CancellationToken, Task<HttpResponseMessage>>[] _script;
        private int _calls;

        public ScriptedEntra(params Func<CancellationToken, Task<HttpResponseMessage>>[] script) => _script = script;

        public int Calls => Volatile.Read(ref _calls);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            int index = Math.Min(Interlocked.Increment(ref _calls) - 1, _script.Length - 1);
            return _script[index](cancellationToken);
        }
    }

    private sealed class TestHost : IDisposable
    {
        private readonly ServiceProvider _provider;

        private HttpClient? _client;

        private TestHost(ServiceProvider provider, CapturedLogs logs)
        {
            _provider = provider;
            Logs = logs;
        }

        /// <summary>Created on first use: building the pipeline reads the settings, which a test may have made invalid.</summary>
        public HttpClient Client => _client ??= _provider.GetRequiredService<IHttpClientFactory>().CreateClient(EntraMetadataHttpClient.Name);
        public CapturedLogs Logs { get; }
        public IServiceProvider Services => _provider;

        /// <summary>
        /// Short test timings by default (1 ms retry delay, 5 s attempt timeout, minimum of 4
        /// calls for the circuit); a test overrides only the setting it is about.
        /// </summary>
        public static TestHost Create(ScriptedEntra entra, params (string Setting, string Value)[] overrides)
        {
            var settings = new Dictionary<string, string?>
            {
                [$"{EntraHttpResilienceOptions.SectionName}:RetryBaseDelay"] = "00:00:00.001",
                [$"{EntraHttpResilienceOptions.SectionName}:AttemptTimeout"] = "00:00:05",
            };
            foreach ((string setting, string value) in overrides)
                settings[$"{EntraHttpResilienceOptions.SectionName}:{setting}"] = value;

            var logs = new CapturedLogs();
            var services = new ServiceCollection();
            services.AddSingleton<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(settings).Build());
            services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Information).AddProvider(logs));
            services.AddEntraMetadataHttpClient();
            // Last registration wins: the real pipeline stays, only the bottom of it changes.
            services.AddHttpClient(EntraMetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => entra);

            return new TestHost(services.BuildServiceProvider(), logs);
        }

        public void Dispose()
        {
            _client?.Dispose();
            _provider.Dispose();
        }
    }

    /// <summary>Collects the messages of the resilience logger, by level.</summary>
    private sealed class CapturedLogs : ILoggerProvider
    {
        private readonly List<(LogLevel Level, string Message)> _entries = [];

        public IReadOnlyList<string> Warnings => Messages(LogLevel.Warning);
        public IReadOnlyList<string> Informations => Messages(LogLevel.Information);

        private List<string> Messages(LogLevel level)
        {
            lock (_entries)
                return _entries.Where(e => e.Level == level).Select(e => e.Message).ToList();
        }

        public ILogger CreateLogger(string categoryName) =>
            categoryName == EntraMetadataHttpClient.LoggerCategory ? new Capture(this) : new NullLogger();

        public void Dispose() { }

        private sealed class Capture(CapturedLogs owner) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            {
                lock (owner._entries)
                    owner._entries.Add((logLevel, formatter(state, exception)));
            }
        }

        private sealed class NullLogger : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
            public bool IsEnabled(LogLevel logLevel) => false;
            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) { }
        }
    }
}
