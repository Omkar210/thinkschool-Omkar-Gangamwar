using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using QuotesApi.Extensions;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// With OTEL_EXPORTER_OTLP_ENDPOINT set, the app really sends its spans out over OTLP (what
/// Jaeger, the Aspire dashboard or an OpenTelemetry Collector receive). A plain HttpListener plays
/// the collector: OTLP over HTTP is a POST of protobuf bytes to /v1/traces.
/// </summary>
[Collection(TracingCollection.Name)]
public sealed class OtlpExportTests
{
    [Fact]
    public async Task WithAnOtlpEndpoint_TheRequestsSpansAreSentToIt()
    {
        int port = FreeTcpPort();
        using var collector = new HttpListener();
        collector.Prefixes.Add($"http://localhost:{port}/");
        collector.Start();
        Task<(string Path, string? ContentType, byte[] Body)> received = ReceiveOneAsync(collector);

        using var factory = new QuotesApiFactory(new SystemClock());
        WebApplicationFactory<Program> exporting = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting(TelemetryServiceExtensions.OtlpEndpointSetting, $"http://localhost:{port}");
            // gRPC is the default; HTTP/protobuf lets a plain HttpListener stand in for the collector.
            builder.UseSetting("OTEL_EXPORTER_OTLP_PROTOCOL", "http/protobuf");
        });

        await exporting.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.com", password = "x" });

        // Stopping the host shuts the tracer provider down, which flushes the batched spans now
        // instead of on the exporter's 5-second schedule.
        exporting.Dispose();

        (string path, string? contentType, byte[] body) = await received.WaitAsync(TimeSpan.FromSeconds(30));

        Assert.Equal("/v1/traces", path);
        Assert.Equal("application/x-protobuf", contentType);
        // Protobuf stores strings as plain UTF-8, so the service name and our span name are readable.
        string text = Encoding.UTF8.GetString(body);
        Assert.Contains("QuotesApi", text);
        Assert.Contains("verify-password", text);
    }

    private static async Task<(string, string?, byte[])> ReceiveOneAsync(HttpListener listener)
    {
        HttpListenerContext context = await listener.GetContextAsync();
        using var body = new MemoryStream();
        await context.Request.InputStream.CopyToAsync(body);
        context.Response.StatusCode = 200;
        context.Response.Close();
        return (context.Request.Url!.AbsolutePath, context.Request.ContentType, body.ToArray());
    }

    private static int FreeTcpPort()
    {
        var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        int port = ((IPEndPoint)probe.LocalEndpoint).Port;
        probe.Stop();
        return port;
    }
}
