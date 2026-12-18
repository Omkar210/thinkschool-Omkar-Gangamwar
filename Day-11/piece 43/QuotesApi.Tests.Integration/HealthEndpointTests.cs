using System.Net;
using System.Text.Json;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// GET /health: what a container platform (Azure Container Apps, Kubernetes, docker) calls to
/// learn whether the process is up. It must work without a token, and it must say which app and
/// which version answered, so a person can tell they reached the right container.
/// </summary>
public sealed class HealthEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public async Task Health_WithoutAToken_Returns200AndSaysWhichAppAnswered()
    {
        HttpClient client = _factory.CreateClient(); // no Authorization header

        HttpResponseMessage response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Healthy", body.GetProperty("status").GetString());
        Assert.Equal("QuotesApi", body.GetProperty("service").GetString());
        Assert.Equal("0.1.0", body.GetProperty("version").GetString());
    }

    [Fact]
    public async Task Health_DoesNotReveal_ConnectionStringsOrKeys()
    {
        HttpClient client = _factory.CreateClient();

        string body = await (await client.GetAsync("/health")).Content.ReadAsStringAsync();

        Assert.DoesNotContain("Password", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(_factory.SigningKeyBase64, body);
        Assert.DoesNotContain("Server=", body, StringComparison.OrdinalIgnoreCase);
    }

    public void Dispose() => _factory.Dispose();
}
