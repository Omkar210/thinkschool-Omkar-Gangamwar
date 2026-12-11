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

    public async Task<IReadOnlyList<Quote>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct)
    {
        // ids.Contains(...) becomes one "WHERE [Id] IN (...)" for the whole list, instead of one
        // query per id. The soft-delete filter still applies.
        return await db.Quotes
            .AsNoTracking()
            .Where(q => ids.Contains(q.Id))
            .ToListAsync(ct);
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

    public Task<Quote?> GetForUpdateAsync(int id, CancellationToken ct)
    {
        // Tracked (no AsNoTracking): the same instance is passed to DeleteAsync, so deleting
        // costs one SELECT and one UPDATE, with the ownership check in between.
        return db.Quotes.FirstOrDefaultAsync(q => q.Id == id, ct);
    }

    public async Task DeleteAsync(Quote quote, CancellationToken ct)
    {
        // Soft delete: the row stays (collections may still list this quote's id); the global
        // query filter in QuotesDbContext hides it from every query from now on.
        quote.Delete();
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Quote {QuoteId} soft-deleted",
            quote.Id);
    }
}