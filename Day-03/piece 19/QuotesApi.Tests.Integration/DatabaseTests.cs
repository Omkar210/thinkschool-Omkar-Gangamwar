using System.Net;
using System.Net.Http.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The test database itself: the app's own startup applied every EF Core migration to it, it is
/// the private in-memory database (not a file), and no test sees another test's data.
/// </summary>
public sealed class DatabaseTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public async Task Startup_AppliesEveryMigration_AndLeavesNonePending()
    {
        _factory.CreateClient(); // starts the host; Program.cs runs MigrateAsync
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        IEnumerable<string> applied = await db.Database.GetAppliedMigrationsAsync();
        IEnumerable<string> pending = await db.Database.GetPendingMigrationsAsync();

        Assert.Equal(db.Database.GetMigrations(), applied);
        Assert.Empty(pending);
        Assert.Contains(applied, m => m.EndsWith("_AddQuoteOwner")); // the latest one
    }

    [Fact]
    public async Task Startup_CreatesEveryTableTheModelNeeds()
    {
        _factory.CreateClient();
        // A separate raw connection to the same in-memory database: what really exists, not what
        // EF Core believes exists.
        await using var connection = new SqliteConnection(_factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using SqliteCommand command = connection.CreateCommand();
        command.CommandText = "SELECT name FROM sqlite_master WHERE type = 'table' ORDER BY name";

        var tables = new List<string>();
        await using (SqliteDataReader reader = await command.ExecuteReaderAsync())
        {
            while (await reader.ReadAsync())
                tables.Add(reader.GetString(0));
        }

        Assert.Superset(
            new HashSet<string> { "Quotes", "Collections", "CollectionItems", "Users", "RefreshTokens", "__EFMigrationsHistory" },
            new HashSet<string>(tables));
    }

    [Fact]
    public async Task DbContext_UsesThePrivateInMemoryDatabase_NotAFile()
    {
        _factory.CreateClient();
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        var connection = new SqliteConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.Equal(SqliteOpenMode.Memory, connection.Mode);
        Assert.StartsWith("quotes-tests-", connection.DataSource); // unique per factory
    }

    [Fact]
    public async Task TwoTestHostsAtTheSameTime_DoNotSeeEachOthersData()
    {
        // Deterministic version of the isolation check: both hosts are alive together, so a
        // shared database could not have been thrown away in between.
        HttpClient first = _factory.CreateAuthenticatedClient();
        await first.PostAsJsonAsync("/api/quotes", new { author = "Seneca", text = "In the first host." });
        using var secondFactory = new QuotesApiFactory(new SystemClock());
        HttpClient second = secondFactory.CreateClient();

        int countInSecond = await CountQuotesAsync(second);

        Assert.Equal(1, await CountQuotesAsync(first));
        Assert.Equal(0, countInSecond);
    }

    // Two tests that each create one quote and then expect exactly one. If the database were
    // shared between tests (or survived from an earlier one), whichever ran second would see 2.
    // xUnit gives no ordering guarantee, so this holds only if every test starts empty.

    [Fact]
    public async Task EachTest_StartsWithAnEmptyDatabase_A() => await CreateOneQuoteAndExpectExactlyOneAsync();

    [Fact]
    public async Task EachTest_StartsWithAnEmptyDatabase_B() => await CreateOneQuoteAndExpectExactlyOneAsync();

    private async Task CreateOneQuoteAndExpectExactlyOneAsync()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        Assert.Equal(0, await CountQuotesAsync(client));

        HttpResponseMessage created = await client.PostAsJsonAsync("/api/quotes", new { author = "Seneca", text = "Only one." });

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(1, await CountQuotesAsync(client));
    }

    private static async Task<int> CountQuotesAsync(HttpClient client)
    {
        var page = await client.GetFromJsonAsync<QuotePage>("/api/quotes");
        return page!.TotalCount;
    }

    private sealed record QuotePage(int TotalCount);

    public void Dispose() => _factory.Dispose();
}
