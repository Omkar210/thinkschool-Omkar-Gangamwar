using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Extensions;

/// <summary>
/// Day 11 profiling exercise. The endpoint can answer the same question in two ways, chosen by
/// the "mode" query string, so the slow way and the fixed way can be measured side by side:
///   mode=nplus1 (default): deliberately slow, one query per author.
///   mode=single:           the fix, one query for all the authors' quotes.
/// It is only mapped when "Perf:EnableSlowEndpoint" is true (see Program.cs), so it can never
/// reach a normal deployment.
/// </summary>
public static class PerfEndpointRouteBuilderExtensions
{
    public const string EnableSettingName = "Perf:EnableSlowEndpoint";
    public const int MaxTake = 500;
    public const string ModeNPlusOne = "nplus1";
    public const string ModeSingle = "single";

    public static IEndpointRouteBuilder MapPerfEndpoints(this IEndpointRouteBuilder app)
    {
        // Read-only, so (like GET /api/quotes) it needs no sign-in. That keeps the load test simple.
        app.MapGet("/api/perf/authors-with-quotes", async (
            QuotesDbContext db,
            int take = 50,
            string mode = ModeNPlusOne,
            CancellationToken ct = default) =>
        {
            if (take < 1 || take > MaxTake)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["take"] = [$"take must be between 1 and {MaxTake}."]
                });
            }

            if (mode != ModeNPlusOne && mode != ModeSingle)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["mode"] = [$"mode must be '{ModeNPlusOne}' or '{ModeSingle}'."]
                });
            }

            // Query 1: the first "take" distinct authors (the same in both modes).
            List<string> authors = await db.Quotes
                .Select(q => q.Author)
                .Distinct()
                .OrderBy(author => author)
                .Take(take)
                .ToListAsync(ct);

            List<AuthorWithQuotesResponse> result = mode == ModeSingle
                ? await LoadWithOneQueryAsync(db, authors, ct)
                : await LoadWithOneQueryPerAuthorAsync(db, authors, ct);

            return Results.Ok(result);
        });

        return app;
    }

    /// <summary>
    /// THE SLOW WAY, kept exactly as first written.
    /// PROBLEM 1 (N+1): one extra database round trip for every author.
    /// PROBLEM 2 (missing index): each of those queries filters on Author, which has no index
    ///   (until the migration that adds one), so each one scans the whole Quotes table to find ~100 rows.
    /// Also wasteful: it loads whole tracked Quote entities, not just the 3 columns used.
    /// </summary>
    private static async Task<List<AuthorWithQuotesResponse>> LoadWithOneQueryPerAuthorAsync(
        QuotesDbContext db,
        List<string> authors,
        CancellationToken ct)
    {
        var result = new List<AuthorWithQuotesResponse>();

        foreach (string author in authors)
        {
            List<Quote> quotes = await db.Quotes
                .Where(q => q.Author == author)
                .ToListAsync(ct);

            var quoteResponses = new List<QuoteResponse>();
            foreach (Quote quote in quotes)
                quoteResponses.Add(new QuoteResponse(quote.Id, quote.Author, quote.Text));

            result.Add(new AuthorWithQuotesResponse(author, quoteResponses));
        }

        return result;
    }

    /// <summary>
    /// THE FIX for problem 1: one query for every author's quotes (author IN (...)), then group
    /// them in memory. Only the 3 columns the response needs are read, straight into the response
    /// type, so no entities are created or tracked.
    /// </summary>
    private static async Task<List<AuthorWithQuotesResponse>> LoadWithOneQueryAsync(
        QuotesDbContext db,
        List<string> authors,
        CancellationToken ct)
    {
        List<QuoteResponse> rows = await db.Quotes
            .Where(q => authors.Contains(q.Author))
            .OrderBy(q => q.Id)
            .Select(q => new QuoteResponse(q.Id, q.Author, q.Text))
            .ToListAsync(ct);

        // SQL Server compares text case-insensitively here (its default collation), so "Seneca"
        // and "seneca" are the same author in the WHERE clause. Group the same way.
        var quotesByAuthor = new Dictionary<string, List<QuoteResponse>>(StringComparer.OrdinalIgnoreCase);
        foreach (QuoteResponse row in rows)
        {
            if (!quotesByAuthor.TryGetValue(row.Author, out List<QuoteResponse>? list))
            {
                list = new List<QuoteResponse>();
                quotesByAuthor[row.Author] = list;
            }

            list.Add(row);
        }

        // Keep the author order from query 1.
        var result = new List<AuthorWithQuotesResponse>();
        foreach (string author in authors)
        {
            quotesByAuthor.TryGetValue(author, out List<QuoteResponse>? quotes);
            result.Add(new AuthorWithQuotesResponse(author, quotes ?? new List<QuoteResponse>()));
        }

        return result;
    }
}
