using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// One success and one failure path for every endpoint that the other integration classes
/// don't already cover, through the real pipeline (routing, JSON binding, middleware, EF Core
/// on SQLite). Every error body is checked to be RFC 9457 ProblemDetails.
/// Auth with and without tokens: SecurityMatrixTests. Login/refresh/logout: AuthTests and
/// RefreshTokenTests. The full endpoint map is in docs/integration-tests.md.
/// </summary>
public sealed class EndpointTests : IDisposable
{
    private static readonly DateTimeOffset Now = new(2026, 4, 1, 9, 0, 0, TimeSpan.Zero);
    private readonly QuotesApiFactory _factory = new(new FakeClock(Now));

    // ---- GET /api/quotes ----

    [Fact]
    public async Task ListQuotes_EmptyDatabase_Returns200WithEmptyPage()
    {
        HttpClient client = _factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement page = await ReadJsonAsync(response);
        Assert.Equal(0, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(0, page.GetProperty("items").GetArrayLength());
    }

    [Fact]
    public async Task ListQuotes_SecondPageOfTwo_ReturnsTheRemainingQuoteInIdOrder()
    {
        HttpClient writer = _factory.CreateAuthenticatedClient();
        await CreateQuoteAsync(writer, "First");
        await CreateQuoteAsync(writer, "Second");
        await CreateQuoteAsync(writer, "Third");

        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/quotes?page=2&size=2");

        JsonElement page = await ReadJsonAsync(response);
        Assert.Equal(3, page.GetProperty("totalCount").GetInt32());
        Assert.Equal(2, page.GetProperty("page").GetInt32());
        JsonElement only = Assert.Single(page.GetProperty("items").EnumerateArray());
        Assert.Equal("Third", only.GetProperty("author").GetString());
    }

    [Fact]
    public async Task ListQuotes_InvalidPaging_Returns400ValidationProblemDetails()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/quotes?page=0&size=101");

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("Page must be at least 1.", problem.GetProperty("errors").GetProperty("page")[0].GetString());
        Assert.Equal("Size must be between 1 and 100.", problem.GetProperty("errors").GetProperty("size")[0].GetString());
    }

    // ---- GET /api/quotes/{id} ----

    [Fact]
    public async Task GetQuote_Existing_Returns200WithTheQuote()
    {
        int id = await CreateQuoteAsync(_factory.CreateAuthenticatedClient(), "Seneca");

        HttpResponseMessage response = await _factory.CreateClient().GetAsync($"/api/quotes/{id}");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement quote = await ReadJsonAsync(response);
        Assert.Equal(id, quote.GetProperty("id").GetInt32());
        Assert.Equal("Seneca", quote.GetProperty("author").GetString());
    }

    [Fact]
    public async Task GetQuote_Missing_Returns404()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/quotes/424242");

        // Note: this endpoint answers 404 with an empty body (Results.NotFound()), unlike the
        // collection endpoints, which return ProblemDetails. Recorded as a known inconsistency.
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---- POST /api/quotes ----

    [Fact]
    public async Task CreateQuote_Valid_Returns201WithLocationThatResolves()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/quotes", new { author = "Ada", text = "Imagination." });

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Uri location = response.Headers.Location!;
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync(location)).StatusCode);
    }

    [Fact]
    public async Task CreateQuote_InvalidFields_Returns400ValidationProblemDetailsForBothFields()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/quotes", new { author = " ", text = "" });

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty("author", out _));
        Assert.True(problem.GetProperty("errors").TryGetProperty("text", out _));
    }

    [Fact]
    public async Task CreateQuote_MalformedJson_Returns400ProblemDetails()
    {
        // Goes through ExceptionHandlingMiddleware: model binding throws BadHttpRequestException.
        HttpClient client = _factory.CreateAuthenticatedClient();
        using var body = new StringContent("{ \"author\": \"Ada\", ", Encoding.UTF8, "application/json");

        HttpResponseMessage response = await client.PostAsync("/api/quotes", body);

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        Assert.Equal("The request could not be read.", problem.GetProperty("title").GetString());
    }

    // ---- POST /api/collections and GET /api/collections/{id} ----

    [Fact]
    public async Task CreateThenGetCollection_ReturnsItWithTheCallerAsOwner()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        HttpResponseMessage created = await client.PostAsJsonAsync("/api/collections", new { name = "  Stoics  " });
        int id = (await ReadJsonAsync(created)).GetProperty("id").GetInt32();

        HttpResponseMessage response = await _factory.CreateClient().GetAsync($"/api/collections/{id}");

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement collection = await ReadJsonAsync(response);
        Assert.Equal("Stoics", collection.GetProperty("name").GetString());
        // CreateAuthenticatedClient's user is never saved, so its id (sub) is 0.
        Assert.Equal("local:0", collection.GetProperty("ownerId").GetString());
    }

    [Fact]
    public async Task CreateCollection_NameTooShort_Returns400ValidationProblemDetails()
    {
        // The aggregate throws DomainException; the middleware turns it into ProblemDetails.
        HttpResponseMessage response = await _factory.CreateAuthenticatedClient()
            .PostAsJsonAsync("/api/collections", new { name = "ab" });

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty("name", out _));
        Assert.True(problem.TryGetProperty("traceId", out _));
    }

    [Fact]
    public async Task GetCollection_Missing_Returns404ProblemDetails()
    {
        HttpResponseMessage response = await _factory.CreateClient().GetAsync("/api/collections/424242");

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Collection not found", problem.GetProperty("title").GetString());
    }

    // ---- POST /api/collections/{id}/items ----

    [Fact]
    public async Task AddItem_Valid_Returns200AndStampsTheFakeClockTime()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int quoteId = await CreateQuoteAsync(client, "Seneca");
        int collectionId = await CreateCollectionAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement item = Assert.Single((await ReadJsonAsync(response)).GetProperty("items").EnumerateArray());
        Assert.Equal(Now.UtcDateTime, item.GetProperty("addedAt").GetDateTime().ToUniversalTime());
    }

    [Fact]
    public async Task AddItem_QuoteDoesNotExist_Returns404ProblemDetails()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int collectionId = await CreateCollectionAsync(client);

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId = 424242 });

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.NotFound);
        Assert.Equal("Quote not found", problem.GetProperty("title").GetString());
    }

    [Fact]
    public async Task AddItem_SameQuoteTwice_Returns400ProblemDetails()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int quoteId = await CreateQuoteAsync(client, "Seneca");
        int collectionId = await CreateCollectionAsync(client);
        await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        HttpResponseMessage response = await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        JsonElement problem = await AssertProblemDetailsAsync(response, HttpStatusCode.BadRequest);
        Assert.True(problem.GetProperty("errors").TryGetProperty("quoteId", out _));
    }

    // ---- Helpers ----

    /// <summary>
    /// An error body must be ProblemDetails (RFC 9457): the problem+json media type, and a JSON
    /// object whose "status" matches the HTTP status and which has a "title".
    /// </summary>
    private static async Task<JsonElement> AssertProblemDetailsAsync(HttpResponseMessage response, HttpStatusCode expectedStatus)
    {
        Assert.Equal(expectedStatus, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        JsonElement problem = await ReadJsonAsync(response);
        Assert.Equal((int)expectedStatus, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("title").GetString()));
        return problem;
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client, string author)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/quotes", new { author, text = "Some words." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/collections", new { name = "Favourites" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    public void Dispose() => _factory.Dispose();
}
