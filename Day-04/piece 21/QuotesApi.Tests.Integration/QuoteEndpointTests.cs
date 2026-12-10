using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The Quote rules seen through HTTP: the length limits (author 1-200, text 1-1000) and
/// soft delete (DELETE hides the quote but keeps the row).
/// </summary>
public sealed class QuoteEndpointTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public async Task Post_AuthorOf200Characters_Returns201()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await PostQuoteAsync(client, new string('a', 200), "Valid text");

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task Post_AuthorOf201Characters_Returns400()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await PostQuoteAsync(client, new string('a', 201), "Valid text");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Author must not exceed 200 characters.", await ReadFirstErrorAsync(response, "author"));
    }

    [Fact]
    public async Task Post_TextOf1001Characters_Returns400()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await PostQuoteAsync(client, "Seneca", new string('t', 1001));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Quote text must not exceed 1000 characters.", await ReadFirstErrorAsync(response, "text"));
    }

    [Fact]
    public async Task Post_EmptyBody_Returns400WithBothErrors()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/quotes", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Author is required.", await ReadFirstErrorAsync(response, "author"));
        Assert.Equal("Quote text is required.", await ReadFirstErrorAsync(response, "text"));
    }

    [Fact]
    public async Task Delete_Quote_HidesItButKeepsTheRow()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int quoteId = await CreateQuoteAsync(client);

        HttpResponseMessage deleted = await client.DeleteAsync($"/api/quotes/{quoteId}");

        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync($"/api/quotes/{quoteId}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync($"/api/quotes/{quoteId}")).StatusCode);
        JsonElement page = await ReadJsonAsync(await client.GetAsync("/api/quotes"));
        Assert.Equal(0, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(1, await CountAllQuoteRowsAsync());
    }

    [Fact]
    public async Task AddDeletedQuoteToCollection_Returns404()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int quoteId = await CreateQuoteAsync(client);
        await client.DeleteAsync($"/api/quotes/{quoteId}");
        HttpResponseMessage collection = await client.PostAsJsonAsync(
            "/api/collections", new { name = "Favourites", ownerId = "test-owner" });
        int collectionId = (await ReadJsonAsync(collection)).GetProperty("id").GetInt32();

        HttpResponseMessage response = await client.PostAsJsonAsync(
            $"/api/collections/{collectionId}/items", new { quoteId });

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    private static Task<HttpResponseMessage> PostQuoteAsync(HttpClient client, string author, string text)
    {
        return client.PostAsJsonAsync("/api/quotes", new { author, text });
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client)
    {
        HttpResponseMessage response = await PostQuoteAsync(client, "Seneca", "We suffer more in imagination than in reality.");
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    /// <summary>Counts rows including soft-deleted ones, which the API itself never shows.</summary>
    private async Task<int> CountAllQuoteRowsAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.Quotes.IgnoreQueryFilters().CountAsync();
    }

    private static async Task<string?> ReadFirstErrorAsync(HttpResponseMessage response, string field)
    {
        JsonElement problem = await ReadJsonAsync(response);
        return problem.GetProperty("errors").GetProperty(field)[0].GetString();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public void Dispose() => _factory.Dispose();
}
