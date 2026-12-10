using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Behaviour that depends on the database engine, checked against real SQL Server 2022.
/// The in-memory SQLite of piece 19 could not show any of these: SQLite ignores column lengths,
/// compares text case-sensitively, and has no datetime type at all (it stores text).
/// </summary>
public sealed class SqlServerBehaviourTests : IDisposable
{
    // A time with full .NET precision (100 ns ticks): .1234567 seconds.
    private static readonly DateTimeOffset PreciseNow = new DateTimeOffset(2026, 4, 1, 9, 0, 0, TimeSpan.Zero).AddTicks(1_234_567);

    private readonly QuotesApiFactory _factory = new(new FakeClock(PreciseNow));

    [Fact]
    public async Task CollectionItemTime_ReadBackFromTheDatabase_KeepsFullPrecisionAndIsMarkedUtc()
    {
        // datetime2 keeps 100 ns. The older SQL Server "datetime" type would round .1234567 to
        // .123 (it has 3.33 ms steps), and the API would return a different time than it stored.
        HttpClient client = _factory.CreateAuthenticatedClient();
        int quoteId = await CreateAsync(client, "/api/quotes", new { author = "Seneca", text = "Time." });
        int collectionId = await CreateAsync(client, "/api/collections", new { name = "Timed" });
        await client.PostAsJsonAsync($"/api/collections/{collectionId}/items", new { quoteId });

        // A GET loads the collection from SQL Server (not the object still in memory from the POST).
        HttpResponseMessage response = await _factory.CreateClient().GetAsync($"/api/collections/{collectionId}");

        string addedAt = (await ReadJsonAsync(response)).GetProperty("items")[0].GetProperty("addedAt").GetString()!;
        // The value is UTC, and the JSON must say so ("Z"), or clients read it as their local time.
        Assert.EndsWith("Z", addedAt);
        Assert.Equal(PreciseNow, DateTimeOffset.Parse(addedAt));
    }

    [Fact]
    public async Task QuoteAuthorLongerThanTheColumn_IsRejectedByTheDatabaseItself()
    {
        // Quote.Create already refuses 201 characters. This writes around it, straight to the
        // table, to prove the database enforces the rule too (SQLite would store it silently).
        _factory.CreateClient();
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        string tooLong = new('a', 201);

        SqlException error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlInterpolatedAsync(
            $"INSERT INTO [Quotes] ([Author], [Text], [IsDeleted]) VALUES ({tooLong}, N'Text', 0)"));

        Assert.Equal(2628, error.Number); // "String or binary data would be truncated"
    }

    [Fact]
    public async Task EmailsDifferingOnlyInCase_CollideOnTheUniqueIndex()
    {
        // SQL Server's default collation is case-insensitive, so the unique index on Users.Email
        // treats these as the same email even if a row skips User.NormalizeEmail.
        // On SQLite (binary comparison) both rows would be stored.
        _factory.CreateClient();
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [Users] ([Email], [PasswordHash]) VALUES (N'alice@example.com', N'h')");

        SqlException error = await Assert.ThrowsAsync<SqlException>(() => db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [Users] ([Email], [PasswordHash]) VALUES (N'ALICE@Example.com', N'h')"));

        Assert.Equal(2601, error.Number); // duplicate key in a unique index
    }

    [Fact]
    public async Task EmailLookup_IsCaseInsensitiveOnTheServer()
    {
        // Worth knowing for any future query: string equality in a LINQ query runs on the
        // server, so it follows the server's collation, not C#'s ordinal comparison.
        await _factory.CreateUserAsync("bob@example.com", "irrelevant");
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        bool found = await db.Users.AnyAsync(u => u.Email == "BOB@EXAMPLE.COM");

        Assert.True(found);
    }

    private static async Task<int> CreateAsync(HttpClient client, string path, object body)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync(path, body);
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
