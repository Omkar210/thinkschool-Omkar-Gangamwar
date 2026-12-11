using System.Diagnostics;
using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// With an App Insights connection string, the app sends its telemetry in App Insights' own
/// format, and a request, its trace spans and its log lines arrive tied together by one operation
/// id. A plain HttpListener plays the App Insights ingestion endpoint (the connection string's
/// IngestionEndpoint says where to send), so no Azure account is needed.
/// </summary>
[Collection(TracingCollection.Name)]
public sealed class AzureMonitorExportTests
{
    private const string Email = "omkar@example.com";
    private const string Password = "correct horse battery staple";

    // true: the caller sends a W3C traceparent header (another service in the chain).
    // false: a plain client such as curl or a browser, so the API starts the trace itself.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WithAConnectionString_ARequestItsSpanAndItsLogLineArriveUnderOneOperationId(bool callerSendsTraceparent)
    {
        using var collector = new FakeIngestionEndpoint();
        // Hermetic: no calls to Microsoft's Statsbeat service, no live-metrics channel, nothing
        // written to the offline cache folder.
        Environment.SetEnvironmentVariable("APPLICATIONINSIGHTS_STATSBEAT_DISABLED_ALL", "true");

        using var factory = new QuotesApiFactory(new SystemClock());
        await factory.CreateUserAsync(Email, Password);
        ActivityTraceId traceId = ActivityTraceId.CreateRandom();

        WebApplicationFactory<Program> exporting = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("ApplicationInsights:ConnectionString", collector.ConnectionString);
            builder.UseSetting("AzureMonitor:EnableLiveMetrics", "false");
            builder.UseSetting("AzureMonitor:DisableOfflineStorage", "true");
        });

        var login = new HttpRequestMessage(HttpMethod.Post, "/api/auth/login")
        {
            Content = JsonContent.Create(new { email = Email, password = Password })
        };
        if (callerSendsTraceparent)
        {
            login.Headers.Add("traceparent", $"00-{traceId.ToHexString()}-{ActivitySpanId.CreateRandom().ToHexString()}-01");
        }
        HttpResponseMessage response = await exporting.CreateClient().SendAsync(login);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);

        // Stopping the host flushes the batched telemetry now instead of on the exporter's schedule.
        exporting.Dispose();
        string operationId = callerSendsTraceparent
            ? traceId.ToHexString()
            : await collector.WaitForRequestOperationAsync("POST /api/auth/login");
        // Spans and log lines are sent in separate batches, so wait for each thing asserted below
        // (counting items would stop too early whenever a batch is slower than the others).
        await collector.WaitForItemsAsync(operationId, items =>
            items.Any(item => BaseType(item) == "RequestData")
            && items.Any(item => BaseType(item) == "RemoteDependencyData"
                                 && item.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString() == "verify-password")
            && items.Any(item => BaseType(item) == "MessageData"
                                 && item.GetProperty("data").GetProperty("baseData").GetProperty("message").GetString()!.Contains("logged in")));

        IReadOnlyList<JsonElement> items = collector.ItemsOfOperation(operationId);

        // The request itself: one request item, not two (ASP.NET Core instrumentation is added by
        // our tracing setup and by the Azure Monitor distro; it must only record once).
        JsonElement request = Assert.Single(items, item => BaseType(item) == "RequestData");
        Assert.Equal("POST /api/auth/login", request.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString());

        // Our custom span, as a dependency of that request.
        Assert.Contains(items, item =>
            BaseType(item) == "RemoteDependencyData"
            && item.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString() == "verify-password");

        // The Serilog line "User {UserId} logged in", with UserId as its own searchable property
        // (customDimensions.UserId in KQL), under the same operation id.
        JsonElement log = Assert.Single(items, item =>
            BaseType(item) == "MessageData"
            && item.GetProperty("data").GetProperty("baseData").GetProperty("message").GetString()!.Contains("logged in"));
        JsonElement properties = log.GetProperty("data").GetProperty("baseData").GetProperty("properties");
        Assert.Equal("1", properties.GetProperty("UserId").GetString());
    }

    private static string? BaseType(JsonElement item) =>
        item.TryGetProperty("data", out JsonElement data) && data.TryGetProperty("baseType", out JsonElement type)
            ? type.GetString()
            : null;

    /// <summary>
    /// Accepts POST /v2.1/track like the App Insights ingestion endpoint: a (usually gzip-compressed)
    /// stream of JSON items, one per line. Answers with the "all accepted" reply the exporter expects.
    /// </summary>
    private sealed class FakeIngestionEndpoint : IDisposable
    {
        private readonly HttpListener _listener = new();
        private readonly List<JsonElement> _items = [];
        private readonly object _lock = new();

        public FakeIngestionEndpoint()
        {
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            int port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();

            _listener.Prefixes.Add($"http://localhost:{port}/");
            _listener.Start();
            ConnectionString = $"InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=http://localhost:{port}/";
            _ = Task.Run(ReceiveLoopAsync);
        }

        public string ConnectionString { get; }

        public IReadOnlyList<JsonElement> ItemsOfOperation(string operationId)
        {
            lock (_lock)
            {
                return _items
                    .Where(item => item.TryGetProperty("tags", out JsonElement tags)
                                   && tags.TryGetProperty("ai.operation.id", out JsonElement id)
                                   && id.GetString() == operationId)
                    .ToList();
            }
        }

        /// <summary>The operation id of the first request item with this name (when the caller did not choose one).</summary>
        public async Task<string> WaitForRequestOperationAsync(string requestName)
        {
            for (int attempt = 0; attempt < 100; attempt++)
            {
                lock (_lock)
                {
                    foreach (JsonElement item in _items)
                    {
                        if (BaseType(item) == "RequestData"
                            && item.GetProperty("data").GetProperty("baseData").GetProperty("name").GetString() == requestName)
                        {
                            return item.GetProperty("tags").GetProperty("ai.operation.id").GetString()!;
                        }
                    }
                }

                await Task.Delay(100);
            }

            throw new TimeoutException($"No request item named '{requestName}' arrived.");
        }

        public async Task WaitForItemsAsync(string operationId, Func<IReadOnlyList<JsonElement>, bool> isComplete)
        {
            for (int attempt = 0; attempt < 150; attempt++)
            {
                if (isComplete(ItemsOfOperation(operationId)))
                    return;

                await Task.Delay(100);
            }

            // Not an error here: the assertions that follow name exactly what is missing.
        }

        private async Task ReceiveLoopAsync()
        {
            while (_listener.IsListening)
            {
                HttpListenerContext context;
                try
                {
                    context = await _listener.GetContextAsync();
                }
                catch (Exception) when (!_listener.IsListening)
                {
                    return;
                }

                using var raw = new MemoryStream();
                await context.Request.InputStream.CopyToAsync(raw);
                raw.Position = 0;

                Stream body = context.Request.Headers["Content-Encoding"] == "gzip"
                    ? new GZipStream(raw, CompressionMode.Decompress)
                    : raw;
                string text = await new StreamReader(body, Encoding.UTF8).ReadToEndAsync();

                int received = 0;
                foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    JsonElement item = JsonDocument.Parse(line).RootElement.Clone();
                    lock (_lock) _items.Add(item);
                    received++;
                }

                byte[] reply = Encoding.UTF8.GetBytes($$"""{"itemsReceived":{{received}},"itemsAccepted":{{received}},"errors":[]}""");
                context.Response.StatusCode = 200;
                context.Response.ContentType = "application/json";
                await context.Response.OutputStream.WriteAsync(reply);
                context.Response.Close();
            }
        }

        public void Dispose() => _listener.Close();
    }
}
