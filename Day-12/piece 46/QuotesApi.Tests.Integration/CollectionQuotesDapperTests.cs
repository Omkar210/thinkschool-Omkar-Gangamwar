using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Contracts;
using QuotesApi.Queries;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The Dapper version of the collection-page query must give exactly the same answer as the EF
/// version, in every case that matters (order, soft-deleted quotes, empty, unknown). A faster
/// query that returns different data is a bug, so this is checked before any timing is taken.
/// Both handlers run against the same real SQL Server database.
/// </summary>
public sealed class CollectionQuotesDapperTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    // Records holding lists are not equal by value, so the two answers are compared as JSON text.
    private static string Json(CollectionQuotesResponse? page) => JsonSerializer.Serialize(page);

    private async Task<(CollectionQuotesResponse? Ef, CollectionQuotesResponse? Dapper)> RunBothAsync(int collectionId)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var query = new GetCollectionQuotesQuery(collectionId);

        CollectionQuotesResponse? ef = await scope.ServiceProvider
            .GetRequiredService<GetCollectionQuotesHandler>().HandleAsync(query, CancellationToken.None);
        CollectionQuotesResponse? dapper = await scope.ServiceProvider
            .GetRequiredService<GetCollectionQuotesDapperHandler>().HandleAsync(query, CancellationToken.None);

        return (ef, dapper);
    }

    [Fact]
    public async Task GivesTheSameQuotesInTheSameOrder_AsTheEfVersion()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int first = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "First quote.");
        int second = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Aurelius", "Second quote.");
        int third = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Epictetus", "Third quote.");
        int collectionId = await CollectionQuotesEndpointTests.CreateCollectionAsync(client, third, first, second); // out of id order

        var (ef, dapper) = await RunBothAsync(collectionId);

        Assert.NotNull(dapper);
        Assert.Equal(["Third quote.", "First quote.", "Second quote."], dapper.Quotes.Select(q => q.Text).ToArray());
        Assert.Equal("Favourites", dapper.Name);
        Assert.Equal(Json(ef), Json(dapper));
    }

    [Fact]
    public async Task ASoftDeletedQuote_IsLeftOut_ByTheHandWrittenSql()
    {
        // The EF version gets this from the global query filter. The Dapper SQL has to say
        // "IsDeleted = 0" itself: this test is what notices if it is ever forgotten.
        HttpClient client = _factory.CreateAuthenticatedClient();
        int keep = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "Keep me.");
        int remove = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Aurelius", "Delete me.");
        int collectionId = await CollectionQuotesEndpointTests.CreateCollectionAsync(client, keep, remove);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/quotes/{remove}")).StatusCode);

        var (ef, dapper) = await RunBothAsync(collectionId);

        Assert.NotNull(dapper);
        Assert.Equal(["Keep me."], dapper.Quotes.Select(q => q.Text).ToArray());
        Assert.Equal(Json(ef), Json(dapper));
    }

    [Fact]
    public async Task AllQuotesDeleted_StillReturnsTheCollectionWithAnEmptyList()
    {
        // Why the IsDeleted test is in the JOIN's ON clause and not in WHERE: a WHERE would
        // remove the collection's only row and the collection would look like it does not exist.
        HttpClient client = _factory.CreateAuthenticatedClient();
        int only = await CollectionQuotesEndpointTests.CreateQuoteAsync(client, "Seneca", "Soon gone.");
        int collectionId = await CollectionQuotesEndpointTests.CreateCollectionAsync(client, only);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync($"/api/quotes/{only}")).StatusCode);

        var (ef, dapper) = await RunBothAsync(collectionId);

        Assert.NotNull(dapper);
        Assert.Equal("Favourites", dapper.Name);
        Assert.Empty(dapper.Quotes);
        Assert.Equal(Json(ef), Json(dapper));
    }

    [Fact]
    public async Task AnEmptyCollection_ReturnsAnEmptyList()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        int collectionId = await CollectionQuotesEndpointTests.CreateCollectionAsync(client);

        var (ef, dapper) = await RunBothAsync(collectionId);

        Assert.NotNull(dapper);
        Assert.Empty(dapper.Quotes);
        Assert.Equal(Json(ef), Json(dapper));
    }

    [Fact]
    public async Task AnUnknownCollection_ReturnsNull_LikeTheEfVersion()
    {
        var (ef, dapper) = await RunBothAsync(99999);

        Assert.Null(ef);
        Assert.Null(dapper);
    }

    public void Dispose() => _factory.Dispose();
}
