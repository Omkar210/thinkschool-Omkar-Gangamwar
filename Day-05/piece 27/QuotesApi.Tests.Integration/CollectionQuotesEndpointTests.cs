using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>GET /api/collections/{id}/quotes: the quotes in a collection, with their text.</summary>
public sealed class CollectionQuotesEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public async Task ReturnsTheQuotesWithTheirText_InTheOrderTheyWereAdded()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int first = await CreateQuoteAsync(client, "Seneca", "First quote.");
        int second = await CreateQuoteAsync(client, "Aurelius", "Second quote.");
        int third = await CreateQuoteAsync(client, "Epictetus", "Third quote.");
        int collectionId = await CreateCollectionAsync(client, third, first, second); // added out of id order

        HttpResponseMessage response = await client.GetAsync($"/api/collections/{collectionId}/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Favourites", body.GetProperty("name").GetString());
        string[] texts = body.GetProperty("quotes").EnumerateArray().Select(q => q.GetProperty("text").GetString()!).ToArray();
        Assert.Equal(["Third quote.", "First quote.", "Second quote."], texts);
        Assert.Equal("Epictetus", body.GetProperty("quotes")[0].GetProperty("author").GetString());
    }

    [Fact]
    public async Task ASoftDeletedQuote_IsLeftOut()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int keep = await CreateQuoteAsync(client, "Seneca", "Keep me.");
        int remove = await CreateQuoteAsync(client, "Aurelius", "Delete me.");
        int collectionId = await CreateCollectionAsync(client, keep, remove);
        HttpResponseMessage deleted = await client.DeleteAsync($"/api/quotes/{remove}");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);

        HttpResponseMessage response = await client.GetAsync($"/api/collections/{collectionId}/quotes");

        JsonElement body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        string text = Assert.Single(body.GetProperty("quotes").EnumerateArray()).GetProperty("text").GetString()!;
        Assert.Equal("Keep me.", text);
    }

    [Fact]
    public async Task AnEmptyCollection_ReturnsAnEmptyList()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int collectionId = await CreateCollectionAsync(client);

        HttpResponseMessage response = await client.GetAsync($"/api/collections/{collectionId}/quotes");

        JsonElement body = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal(0, body.GetProperty("quotes").GetArrayLength());
    }

    [Fact]
    public async Task AnUnknownCollection_Returns404()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/collections/99999/quotes");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    internal static async Task<int> CreateQuoteAsync(HttpClient client, string author, string text)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();
    }

    internal static async Task<int> CreateCollectionAsync(HttpClient client, params int[] quoteIds)
    {
        HttpResponseMessage created = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        int collectionId = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();

        foreach (int quoteId in quoteIds)
        {
            HttpResponseMessage added = await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });
            Assert.Equal(HttpStatusCode.OK, added.StatusCode);
        }

        return collectionId;
    }

    public void Dispose() => _factory.Dispose();
}
