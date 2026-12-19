using Dapper;
using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;

namespace QuotesApi.Queries;

/// <summary>
/// The same query as <see cref="GetCollectionQuotesHandler"/> (the collection page), written
/// with Dapper: hand-written SQL, no change tracker, no LINQ translation. It returns the same
/// <see cref="CollectionQuotesResponse"/>, so the two can be compared row for row and by time.
///
/// What EF did for us that we now do by hand:
///   - The soft-delete rule. EF adds "WHERE NOT IsDeleted" to every Quotes query through the
///     global query filter. Dapper knows nothing about it, so "q.IsDeleted = 0" is written here.
///     Forget it and deleted quotes leak into the page.
///   - Table and column names. EF takes them from the model; here they are strings the compiler
///     cannot check. Rename a column and this fails at run time, not at build time.
///   - Turning flat rows into a nested object. One SQL row per quote comes back, and the loop
///     below builds the "collection with its list of quotes" shape.
///
/// What stays the same: the value goes in as a parameter (@CollectionId), never glued into the
/// SQL text, so it is safe against SQL injection just like the EF version.
/// </summary>
public sealed class GetCollectionQuotesDapperHandler
{
    // LEFT JOINs keep a collection that has no quotes (one row, quote columns NULL) so it can be
    // told apart from "no such collection" (zero rows). The IsDeleted test is in the ON clause,
    // not in WHERE: a WHERE on Quotes would drop the collection row of a collection whose quotes
    // are all deleted. The item's own Id breaks ties in AddedAt, as in the EF version.
    private const string Sql = """
        SELECT c.Id AS CollectionId, c.Name AS CollectionName,
               q.Id AS QuoteId, q.Author AS Author, q.[Text] AS QuoteText
        FROM Collections AS c
        LEFT JOIN CollectionItems AS i ON i.CollectionId = c.Id
        LEFT JOIN Quotes AS q ON q.Id = i.QuoteId AND q.IsDeleted = 0
        WHERE c.Id = @CollectionId
        ORDER BY i.AddedAt, i.Id
        """;

    private readonly QuotesDbContext _db;

    public GetCollectionQuotesDapperHandler(QuotesDbContext db)
    {
        _db = db;
    }

    // One flat row of the result. Dapper fills the properties by column name.
    private sealed class Row
    {
        public int CollectionId { get; set; }
        public string CollectionName { get; set; } = string.Empty;
        public int? QuoteId { get; set; }
        public string? Author { get; set; }
        public string? QuoteText { get; set; }
    }

    /// <summary>The read model, or null if no collection has this id.</summary>
    public async Task<CollectionQuotesResponse?> HandleAsync(GetCollectionQuotesQuery query, CancellationToken ct)
    {
        // Same connection (and the same connection pool) the EF version uses, so the timing
        // comparison measures the query code, not a different connection setup. Dapper opens it
        // for the call and closes it again when EF had not opened it.
        var connection = _db.Database.GetDbConnection();

        var command = new CommandDefinition(Sql, new { query.CollectionId }, cancellationToken: ct);
        IEnumerable<Row> rows = await connection.QueryAsync<Row>(command);

        Row? first = null;
        var quotes = new List<QuoteResponse>();
        foreach (Row row in rows)
        {
            first ??= row;

            // A collection with no quotes, or an item whose quote is soft-deleted, has NULL quote columns.
            if (row.QuoteId is null)
                continue;

            quotes.Add(new QuoteResponse(row.QuoteId.Value, row.Author!, row.QuoteText!));
        }

        if (first is null)
            return null;

        return new CollectionQuotesResponse(first.CollectionId, first.CollectionName, quotes);
    }
}
