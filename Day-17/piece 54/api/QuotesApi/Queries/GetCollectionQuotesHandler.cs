using Microsoft.EntityFrameworkCore;
using QuotesApi.Contracts;
using QuotesApi.Data;

namespace QuotesApi.Queries;

/// <summary>
/// Handles <see cref="GetCollectionQuotesQuery"/> with ONE SQL command.
///
/// Why it uses the DbContext directly and not ICollectionRepository: the repository exists to load
/// and save the Collection aggregate, so it can enforce the rules when something changes. A read
/// changes nothing, so there are no rules to protect. Loading the aggregate here only to copy
/// ids out of it, then asking the database again for the quote text, was two round trips and a
/// pile of tracked objects for a screen that needs name + quotes.
///
/// The query asks the database for exactly the screen's shape:
///   - AsNoTracking: nothing is tracked or saved, so EF skips the change-tracking work.
///   - Select(new ...): only the columns the screen needs are read.
///   - join to Quotes: the soft-delete query filter on Quote still applies, so a deleted quote
///     is left out, as before.
///   - orderby: the quotes come back in the order they were added to the collection.
/// </summary>
public sealed class GetCollectionQuotesHandler
{
    private readonly QuotesDbContext _db;

    public GetCollectionQuotesHandler(QuotesDbContext db)
    {
        _db = db;
    }

    /// <summary>The read model, or null if no collection has this id.</summary>
    public async Task<CollectionQuotesResponse?> HandleAsync(GetCollectionQuotesQuery query, CancellationToken ct)
    {
        // The collection row and its quotes in one round trip. "Quotes" is a collection inside the
        // projection, which EF translates to a join and groups back together when it reads the rows.
        var page = await _db.Collections
            .AsNoTracking()
            .Where(collection => collection.Id == query.CollectionId)
            .Select(collection => new
            {
                collection.Id,
                collection.Name,
                Quotes = (
                    from item in collection.Items
                    join quote in _db.Quotes on item.QuoteId equals quote.Id
                    // AddedAt first; the item's database id breaks ties (rows are inserted in the
                    // order they were added), so the order is the same every time.
                    orderby item.AddedAt, EF.Property<int>(item, "Id")
                    select new QuoteResponse(quote.Id, quote.Author, quote.Text)).ToList()
            })
            .SingleOrDefaultAsync(ct);

        if (page is null)
            return null;

        return new CollectionQuotesResponse(page.Id, page.Name, page.Quotes);
    }
}
