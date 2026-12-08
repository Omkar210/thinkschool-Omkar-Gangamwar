using QuotesApi.Domain;

namespace QuotesApi.Repositories;

/// <summary>
/// One repository per aggregate root. It loads and saves a whole Collection (with its items);
/// there is no way to load or save a CollectionItem on its own.
/// </summary>
public interface ICollectionRepository
{
    Task<Collection?> GetByIdAsync(int id, CancellationToken ct);

    Task AddAsync(Collection collection, CancellationToken ct);

    /// <summary>Saves changes made through the aggregate's methods (AddItem, RemoveItem).</summary>
    Task UpdateAsync(Collection collection, CancellationToken ct);

    Task DeleteAsync(Collection collection, CancellationToken ct);
}
