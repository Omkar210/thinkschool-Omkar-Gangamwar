using System.Net;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// GET /api/quotes/batch?ids=3&amp;ids=1&amp;ids=2: several quotes by id in ONE request and ONE SQL command.
/// It is the public face of IQuoteRepository.GetByIdsAsync.
/// </summary>
public sealed class QuoteBatchEndpointTests : IDisposable
{
    private readonly CountingCommandInterceptor _sql = new();
    private readonly QuotesApiFactory _factory;

    public QuoteBatchEndpointTests()
    {
        _factory = new QuotesApiFactory(new SystemClock(), services =>
            services.ConfigureDbContext<QuotesDbContext>(options => options.AddInterceptors(_sql)));
    }

    private static async Task<JsonElement> ReadAsync(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    private static string[] Texts(JsonElement body) =>
        body.GetProperty("items").EnumerateArray().Select(q => q.GetProperty("text").GetString()!).ToArray();

    private static int[] MissingIds(JsonElement body) =>
        body.GetProperty("missingIds").EnumerateArray().Select(i => i.GetInt32()).ToArray();

    [Fact]
    public async Task ReturnsTheQuotes_InTheOrderTheIdsWereAskedFor()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int first = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "First.");
        int second = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Aurelius", "Second.");
        int third = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Epictetus", "Third.");

        HttpResponseMessage response = await _factory.CreateClient()
            .GetAsync($"/api/quotes/batch?ids={third}&ids={first}&ids={second}"); // no sign-in needed, like GET /api/quotes

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadAsync(response);
        Assert.Equal(["Third.", "First.", "Second."], Texts(body));
        Assert.Equal("Epictetus", body.GetProperty("items")[0].GetProperty("author").GetString());
        Assert.Empty(MissingIds(body));
    }

    [Fact]
    public async Task AnIdAskedForTwice_IsReturnedOnce()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int only = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "Only one.");

        HttpResponseMessage response = await client.GetAsync($"/api/quotes/batch?ids={only}&ids={only}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(["Only one."], Texts(await ReadAsync(response)));
    }

    [Fact]
    public async Task UnknownAndSoftDeletedIds_AreReportedAsMissing_WhileTheRestAreStillReturned()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int keep = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "Keep me.");
        int deleted = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Aurelius", "Delete me.");
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/quotes/{deleted}")).StatusCode);

        HttpResponseMessage response = await client.GetAsync($"/api/quotes/batch?ids={keep}&ids={deleted}&ids=999999");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadAsync(response);
        Assert.Equal(["Keep me."], Texts(body));
        Assert.Equal([deleted, 999999], MissingIds(body));
    }

    [Fact]
    public async Task ManyIds_AreAnsweredByExactlyOneSqlCommand()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        var ids = new List<int>();
        for (int i = 1; i <= 8; i++)
            ids.Add(await CollectionQuotesEndpointTests.CreateQuoteAsync(client, $"Author {i}", $"Quote {i}."));

        _sql.IsCounting = true;
        HttpResponseMessage response = await client.GetAsync("/api/quotes/batch?" + string.Join("&", ids.Select(id => $"ids={id}")));
        _sql.IsCounting = false;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(8, Texts(await ReadAsync(response)).Length);
        Assert.Single(_sql.Commands);
    }

    [Fact]
    public async Task NoIds_Returns400()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/quotes/batch");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("ids=0")]
    [InlineData("ids=-5")]
    [InlineData("ids=1&ids=0")]
    public async Task AnIdThatIsNotPositive_Returns400(string query)
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync($"/api/quotes/batch?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MoreIdsThanTheMaximumPageSize_Returns400()
    {
        // The limit is the same MaxPageSize that caps GET /api/quotes (default 100).
        string query = string.Join("&", Enumerable.Range(1, 101).Select(id => $"ids={id}"));

        HttpResponseMessage response = await _factory.CreateClient().GetAsync($"/api/quotes/batch?{query}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task AnIdThatIsNotANumber_Returns400()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/quotes/batch?ids=abc");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    public void Dispose() => _factory.Dispose();
}
