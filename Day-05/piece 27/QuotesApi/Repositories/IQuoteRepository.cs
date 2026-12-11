using QuotesApi.Models;

namespace QuotesApi.Repositories;

public interface IQuoteRepository
{
    Task<(IReadOnlyList<Quote> Items, int TotalCount)>
        GetQuotesAsync(int page, int size, CancellationToken ct);

    Task<Quote?> GetByIdAsync(int id, CancellationToken ct);

    /// <summary>
    /// Loads many quotes with ONE query. Ids that do not exist (or are soft-deleted) are simply
    /// missing from the result. The order of the result is not defined: the caller orders it.
    /// </summary>
    Task<IReadOnlyList<Quote>> GetByIdsAsync(IReadOnlyCollection<int> ids, CancellationToken ct);

    Task<Quote> AddAsync(Quote quote, CancellationToken ct);

    /// <summary>Loads a quote with change tracking, to check who owns it and then delete it.</summary>
    Task<Quote?> GetForUpdateAsync(int id, CancellationToken ct);

    /// <summary>Soft-deletes a quote loaded with <see cref="GetForUpdateAsync"/>.</summary>
    Task DeleteAsync(Quote quote, CancellationToken ct);
}
