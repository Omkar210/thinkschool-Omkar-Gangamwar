using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Pins the HTTP contract of DELETE /api/collections/{id}/items/{quoteId}: 204 when the quote is
/// in the collection, 404 when it is not. The aggregate throws for a missing item; the endpoint
/// checks first, so clients keep getting 404 instead of a 400.
/// </summary>
public sealed class CollectionRemoveItemEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public async Task RemoveItem_QuoteInCollection_Returns204()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int collectionId = await CreateCollectionWithOneQuoteAsync(client);

        HttpResponseMessage response = await client.DeleteAsync($"/api/collections/{collectionId}/items/1");

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task RemoveItem_QuoteNotInCollection_Returns404()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int collectionId = await CreateCollectionWithOneQuoteAsync(client);

        HttpResponseMessage response = await client.DeleteAsync($"/api/collections/{collectionId}/items/999");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        JsonElement problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Quote not in collection", problem.GetProperty("title").GetString());
    }

    private static async Task<int> CreateCollectionWithOneQuoteAsync(HttpClient client)
    {
        HttpResponseMessage quote = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Seneca", text = "Luck is what happens when preparation meets opportunity." });
        Assert.Equal(HttpStatusCode.Created, quote.StatusCode);

        HttpResponseMessage created = await client.PostAsJsonAsync(
            "/api/collections", new { name = "Favourites", ownerId = "test-owner" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        int collectionId = JsonDocument.Parse(await created.Content.ReadAsStringAsync()).RootElement.GetProperty("id").GetInt32();

        HttpResponseMessage added = await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId = 1 });
        Assert.Equal(HttpStatusCode.OK, added.StatusCode);

        return collectionId;
    }

    public void Dispose() => _factory.Dispose();
}
