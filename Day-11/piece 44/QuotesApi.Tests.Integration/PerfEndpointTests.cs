using System.Net;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// GET /api/perf/authors-with-quotes: the Day 11 profiling endpoint.
/// These tests pin down WHAT the endpoint returns (so a performance fix cannot change the answer)
/// and HOW MANY SQL commands it sends (so the N+1 is a measured fact, not a claim).
/// </summary>
public sealed class PerfEndpointTests : IDisposable
{
    private readonly CountingCommandInterceptor _sql = new();
    private readonly QuotesApiFactory _factory;

    public PerfEndpointTests()
    {
        _factory = new QuotesApiFactory(new SystemClock(), services =>
            services.ConfigureDbContext<QuotesDbContext>(options => options.AddInterceptors(_sql)));
    }

    // The endpoint exists only when Perf:EnableSlowEndpoint is true.
    private WebApplicationFactory<Program> FactoryWithEndpointOn() =>
        _factory.WithWebHostBuilder(builder => builder.UseSetting("Perf:EnableSlowEndpoint", "true"));

    [Fact]
    public async Task WhenTheFlagIsOff_TheEndpointDoesNotExist()
    {
        HttpClient client = _factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/perf/authors-with-quotes");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(501)]
    public async Task ATakeOutsideTheAllowedRange_Gets400(int take)
    {
        HttpClient client = FactoryWithEndpointOn().CreateClient();

        HttpResponseMessage response = await client.GetAsync($"/api/perf/authors-with-quotes?take={take}");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task NPlusOneMode_ReturnsTheFirstAuthorsAlphabetically_EachWithTheirQuotes_AndSkipsDeletedQuotes()
    {
        WebApplicationFactory<Program> app = FactoryWithEndpointOn();
        await SeedAsync(app);

        HttpResponseMessage response = await app.CreateClient().GetAsync("/api/perf/authors-with-quotes?take=2");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(
            ["Aurelius: One.|Two.", "Epictetus: Alpha."],
            await ReadAsSummaryAsync(response));
    }

    [Fact]
    public async Task NPlusOneMode_SendsOneCommandForTheAuthorList_PlusOnePerAuthor()
    {
        WebApplicationFactory<Program> app = FactoryWithEndpointOn();
        await SeedAsync(app);

        _sql.IsCounting = true;
        HttpResponseMessage response = await app.CreateClient().GetAsync("/api/perf/authors-with-quotes?take=3");
        _sql.IsCounting = false;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // 1 (author list) + 3 (one query for each of the 3 authors) = 4. This is the N+1.
        Assert.Equal(4, _sql.Commands.Count);
    }

    [Fact]
    public async Task SingleMode_ReturnsExactlyTheSameAnswerAsNPlusOneMode()
    {
        WebApplicationFactory<Program> app = FactoryWithEndpointOn();
        await SeedAsync(app);
        HttpClient client = app.CreateClient();

        HttpResponseMessage slow = await client.GetAsync("/api/perf/authors-with-quotes?take=3&mode=nplus1");
        HttpResponseMessage fast = await client.GetAsync("/api/perf/authors-with-quotes?take=3&mode=single");

        Assert.Equal(HttpStatusCode.OK, fast.StatusCode);
        string[] slowSummary = await ReadAsSummaryAsync(slow);
        string[] fastSummary = await ReadAsSummaryAsync(fast);
        Assert.Equal(3, fastSummary.Length);
        Assert.Equal(slowSummary, fastSummary);
        // Deleted quotes stay hidden in the fast mode too.
        Assert.DoesNotContain(fastSummary, line => line.Contains("Deleted."));
    }

    [Fact]
    public async Task SingleMode_GroupsAnAuthorWrittenInDifferentCaseTogether_LikeSqlServerDoes()
    {
        // The database treats "Seneca" and "seneca" as one author (case-insensitive collation), so
        // the one-query mode must not split their quotes into two groups or lose one of them.
        WebApplicationFactory<Program> app = FactoryWithEndpointOn();
        await SeedAsync(app);

        HttpResponseMessage fast = await app.CreateClient().GetAsync("/api/perf/authors-with-quotes?take=3&mode=single");

        string[] summary = await ReadAsSummaryAsync(fast);
        string senecaLine = Assert.Single(summary, line => line.StartsWith("Seneca:", StringComparison.OrdinalIgnoreCase));
        Assert.EndsWith(": Delta.|Gamma.", senecaLine);
    }

    [Fact]
    public async Task SingleMode_SendsTwoCommandsNoMatterHowManyAuthors()
    {
        WebApplicationFactory<Program> app = FactoryWithEndpointOn();
        await SeedAsync(app);

        _sql.IsCounting = true;
        HttpResponseMessage response = await app.CreateClient().GetAsync("/api/perf/authors-with-quotes?take=3&mode=single");
        _sql.IsCounting = false;

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        // 1 (author list) + 1 (all quotes of those authors) = 2, where N+1 mode sent 4 for the same data.
        Assert.Equal(2, _sql.Commands.Count);
    }

    [Fact]
    public async Task AnUnknownMode_Gets400()
    {
        HttpClient client = FactoryWithEndpointOn().CreateClient();

        HttpResponseMessage response = await client.GetAsync("/api/perf/authors-with-quotes?mode=banana");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // Day 11 part 2: the migrations must leave a covering index on Quotes. If someone drops the
    // INCLUDE (Text) again, SQL Server goes back to scanning the table for the one-query mode.
    [Fact]
    public async Task AfterMigrations_TheAuthorIndexHasAuthorAndIsDeletedAsKeysAndTextIncluded()
    {
        _factory.CreateClient(); // starts the host; Program.cs applies the migrations

        await using var connection = new SqlConnection(_factory.DatabaseConnectionString);
        await connection.OpenAsync();
        await using SqlCommand command = connection.CreateCommand();
        command.CommandText = """
            SELECT c.name, ic.is_included_column
            FROM sys.indexes i
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.object_id = OBJECT_ID('Quotes') AND i.name = 'IX_Quotes_Author_IsDeleted'
            ORDER BY ic.is_included_column, ic.key_ordinal
            """;

        var columns = new List<string>();
        await using SqlDataReader reader = await command.ExecuteReaderAsync();
        while (await reader.ReadAsync())
        {
            string role = reader.GetBoolean(1) ? "include" : "key";
            columns.Add($"{role}:{reader.GetString(0)}");
        }

        Assert.Equal(new[] { "key:Author", "key:IsDeleted", "include:Text" }, columns);
    }

    // ---- helpers ----

    /// <summary>
    /// Three authors (Seneca is also written "seneca" once). Aurelius has two live quotes and one
    /// soft-deleted one that must never appear.
    /// </summary>
    private static async Task SeedAsync(WebApplicationFactory<Program> app)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        db.Quotes.Add(NewQuote("Seneca", "Gamma."));
        db.Quotes.Add(NewQuote("seneca", "Delta."));
        db.Quotes.Add(NewQuote("Aurelius", "One."));
        db.Quotes.Add(NewQuote("Epictetus", "Alpha."));
        db.Quotes.Add(NewQuote("Aurelius", "Two."));
        Quote deleted = NewQuote("Aurelius", "Deleted.");
        deleted.Delete();
        db.Quotes.Add(deleted);

        await db.SaveChangesAsync();
    }

    private static Quote NewQuote(string author, string text)
    {
        QuoteCreationResult result = Quote.Create(author, text, "perf-test");
        return result.Quote!;
    }

    /// <summary>
    /// One string per author: "Author: text1|text2". Quotes are sorted by text inside an author,
    /// because the order of rows inside one author is not part of what this endpoint promises.
    /// </summary>
    private static async Task<string[]> ReadAsSummaryAsync(HttpResponseMessage response)
    {
        JsonElement authors = JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
        var summaries = new List<string>();
        foreach (JsonElement author in authors.EnumerateArray())
        {
            string name = author.GetProperty("author").GetString()!;
            string[] texts = author.GetProperty("quotes").EnumerateArray()
                .Select(q => q.GetProperty("text").GetString()!)
                .Order()
                .ToArray();
            summaries.Add($"{name}: {string.Join("|", texts)}");
        }

        return summaries.ToArray();
    }

    public void Dispose() => _factory.Dispose();
}
