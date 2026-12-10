using System.Net;
using System.Net.Http.Json;
using System.Text.Json;

namespace QuotesApi.Tests.Integration;

public sealed class CollectionClockTests : IDisposable
{
    private static readonly DateTimeOffset FixedNow = new(2026, 1, 15, 10, 30, 0, TimeSpan.Zero);

    private readonly FakeClock _clock = new(FixedNow);
    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;

    public CollectionClockTests()
    {
        _factory = new QuotesApiFactory(_clock);
        _client = _factory.CreateAuthenticatedClient();
    }

    [Fact]
    public async Task AddItem_UsesInjectedClock_ForAddedAt()
    {
        // Arrange: two quotes and an empty collection.
        int firstQuoteId = await CreateQuoteAsync("Seneca", "Luck is what happens when preparation meets opportunity.");
        int secondQuoteId = await CreateQuoteAsync("Epictetus", "No man is free who is not master of himself.");
        int collectionId = await CreateCollectionAsync("Stoic favourites");

        // Act: add one quote at the fixed time, move the clock 5 minutes, add the other.
        JsonElement afterFirst = await AddItemAsync(collectionId, firstQuoteId);
        _clock.Advance(TimeSpan.FromMinutes(5));
        JsonElement afterSecond = await AddItemAsync(collectionId, secondQuoteId);

        // Assert: the timestamps are exactly the times our clock reported. With DateTime.UtcNow
        // this test could only check "roughly now".
        DateTimeOffset firstAddedAt = afterFirst.GetProperty("items")[0].GetProperty("addedAt").GetDateTimeOffset();
        Assert.Equal(FixedNow, firstAddedAt);

        DateTimeOffset secondAddedAt = afterSecond.GetProperty("items")[1].GetProperty("addedAt").GetDateTimeOffset();
        Assert.Equal(FixedNow.AddMinutes(5), secondAddedAt);
    }

    private async Task<int> CreateQuoteAsync(string author, string text)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync("/api/quotes", new { author, text });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private async Task<int> CreateCollectionAsync(string name)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync("/api/collections", new { name, ownerId = "test-owner" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private async Task<JsonElement> AddItemAsync(int collectionId, int quoteId)
    {
        HttpResponseMessage response = await _client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
