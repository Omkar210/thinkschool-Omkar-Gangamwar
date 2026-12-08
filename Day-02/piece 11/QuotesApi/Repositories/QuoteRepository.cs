using Microsoft.EntityFrameworkCore;
using QuotesApi.Models;
using QuotesApi.Data;

namespace QuotesApi.Repositories;

public class QuoteRepository(QuotesDbContext db, ILogger<QuoteRepository> logger) : IQuoteRepository
{
    public async Task<(IReadOnlyList<Quote> Items, int TotalCount)>
        GetQuotesAsync(int page, int size, CancellationToken ct)
    {
        var query = db.Quotes.AsNoTracking();

        var totalCount = await query.CountAsync(ct);

        var items = await query
            .OrderBy(q => q.Id)
            .Skip((page-1) * size)
            .Take(size)
            .ToListAsync(ct);

        return (items, totalCount);
    }

    public Task<Quote?> GetByIdAsync(int id, CancellationToken ct)
    {
        return db.Quotes
            .AsNoTracking()
            .FirstOrDefaultAsync(q => q.Id == id, ct);
    }

    public async Task<Quote> AddAsync(Quote quote, CancellationToken ct)
    {
        db.Quotes.Add(quote);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Quote {QuoteId} created by {Author}",
            quote.Id,
            quote.Author);

        return quote;
    }

    public async Task<bool>DeleteAsync(int id, CancellationToken ct)
    {
        var quote = await db.Quotes
            .FirstOrDefaultAsync(q => q.Id == id, ct);

        if (quote is null)
            return false;

        // Soft delete: the row stays (collections may still list this quote's id); the global
        // query filter in QuotesDbContext hides it from every query from now on.
        quote.Delete();
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Quote {QuoteId} soft-deleted",
            quote.Id);

        return true;
    }
}