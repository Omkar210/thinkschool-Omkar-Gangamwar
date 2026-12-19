using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Domain;
using QuotesApi.Repositories;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

public sealed class CollectionCancellationTests : IDisposable
{
    // Long enough for a slow CI machine, short enough that a dropped token fails fast
    // instead of hanging the test run.
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    private readonly PauseOnCollectionItemInsertInterceptor _pauseOnInsert = new();
    private ResponseStatusRecorder? _statusRecorder;
    private QuotesApiFactory? _factory;

    [Fact]
    public async Task AddItem_ClientCancelsDuringSave_Returns499AndSavesNothing()
    {
        // Arrange: a quote and an empty collection, through the normal API.
        HttpClient client = CreateClient();
        int quoteId = await CreateQuoteAsync(client);
        int collectionId = await CreateCollectionAsync(client);

        string addItemPath = $"/api/collections/{collectionId}/items";
        _statusRecorder!.Watch("POST", addItemPath);
        _pauseOnInsert.IsArmed = true;

        // Act: start adding the item, wait until EF is in the middle of saving it, then cancel.
        using var cancellation = new CancellationTokenSource();
        Task<HttpResponseMessage> addItem =
            client.PostAsJsonAsync(addItemPath, new { quoteId }, cancellation.Token);

        await _pauseOnInsert.ReachedInsert.WaitAsync(Timeout);
        cancellation.Cancel();

        // Assert 1: the client gave up and got no response.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => addItem.WaitAsync(Timeout));

        // Assert 2: the server stopped the work and recorded 499 Client Closed Request.
        int serverStatus = await _statusRecorder.Status.WaitAsync(Timeout);
        Assert.Equal(StatusCodes.Status499ClientClosedRequest, serverStatus);

        // Assert 3: the operation did not complete. The insert and the Version bump were in
        // one transaction, so neither was saved.
        _pauseOnInsert.IsArmed = false;
        JsonElement collection = await GetCollectionAsync(client, collectionId);
        Assert.Equal(0, collection.GetProperty("items").GetArrayLength());
        Assert.Equal(0, await ReadVersionAsync(collectionId));
    }

    [Fact]
    public async Task CollectionRepository_AddAsync_WithCancelledToken_ThrowsAndSavesNothing()
    {
        // Arrange: a token that is already cancelled, and the real repository and DbContext.
        CreateClient();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
        ICollectionRepository repository = scope.ServiceProvider.GetRequiredService<ICollectionRepository>();
        var collection = new Collection("Never saved", "test-owner");

        // Act + Assert: EF honours the token the repository passes to SaveChangesAsync.
        await Assert.ThrowsAnyAsync<OperationCanceledException>(
            () => repository.AddAsync(collection, cancellation.Token));

        await using AsyncServiceScope checkScope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = checkScope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        Assert.Equal(0, await db.Collections.CountAsync());
    }

    private HttpClient CreateClient()
    {
        _statusRecorder = new ResponseStatusRecorder();
        _factory = new QuotesApiFactory(new SystemClock(), services =>
        {
            services.ConfigureDbContext<QuotesDbContext>(options => options.AddInterceptors(_pauseOnInsert));
            services.AddSingleton<IStartupFilter>(_statusRecorder);
        },
        // Production, so the Developer Exception Page cannot turn a cancellation into 499 for
        // us: our own middleware has to do it.
        environmentName: "Production");

        return _factory.CreateAuthenticatedClient();
    }

    private static async Task<int> CreateQuoteAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/quotes", new { author = "Seneca", text = "While we wait for life, life passes." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private static async Task<int> CreateCollectionAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(
            "/api/collections", new { name = "Cancelled adds", ownerId = "test-owner" });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return (await ReadJsonAsync(response)).GetProperty("id").GetInt32();
    }

    private static async Task<JsonElement> GetCollectionAsync(HttpClient client, int collectionId)
    {
        HttpResponseMessage response = await client.GetAsync($"/api/collections/{collectionId}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadJsonAsync(response);
    }

    private async Task<int> ReadVersionAsync(int collectionId)
    {
        await using AsyncServiceScope scope = _factory!.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        Collection collection = await db.Collections.AsNoTracking().SingleAsync(c => c.Id == collectionId);
        return collection.Version;
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public void Dispose() => _factory?.Dispose();
}
