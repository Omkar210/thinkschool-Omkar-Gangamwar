using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Extensions;

/// <summary>
/// Day 11 profiling exercise: ONE endpoint that is slow on purpose. It is only mapped when
/// "Perf:EnableSlowEndpoint" is true (see Program.cs), so it can never reach a normal deployment.
/// </summary>
public static class PerfEndpointRouteBuilderExtensions
{
    public const string EnableSettingName = "Perf:EnableSlowEndpoint";
    public const int MaxTake = 500;

    public static IEndpointRouteBuilder MapPerfEndpoints(this IEndpointRouteBuilder app)
    {
        // Read-only, so (like GET /api/quotes) it needs no sign-in. That keeps the load test simple.
        app.MapGet("/api/perf/authors-with-quotes", async (
            QuotesDbContext db,
            int take = 50,
            CancellationToken ct = default) =>
        {
            if (take < 1 || take > MaxTake)
            {
                return Results.ValidationProblem(new Dictionary<string, string[]>
                {
                    ["take"] = [$"take must be between 1 and {MaxTake}."]
                });
            }

            // Query 1: the first "take" distinct authors. Quotes has no index on Author, so SQL
            // Server has to read the whole table to answer this.
            List<string> authors = await db.Quotes
                .Select(q => q.Author)
                .Distinct()
                .OrderBy(author => author)
                .Take(take)
                .ToListAsync(ct);

            var result = new List<AuthorWithQuotesResponse>();

            // PROBLEM 1 (N+1): one extra database round trip for every author.
            // PROBLEM 2 (missing index): each of those queries filters on Author, which has no
            //   index, so each one scans the whole Quotes table to find ~100 rows.
            // Also wasteful: it loads whole tracked Quote entities, not just the 3 columns used.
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

            return Results.Ok(result);
        });

        return app;
    }
}
