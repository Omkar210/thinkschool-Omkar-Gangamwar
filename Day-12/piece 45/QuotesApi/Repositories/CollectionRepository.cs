using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Domain;

namespace QuotesApi.Repositories;

public class CollectionRepository(QuotesDbContext db, ILogger<CollectionRepository> logger) : ICollectionRepository
{
    public Task<Collection?> GetByIdAsync(int id, CancellationToken ct)
    {
        // Tracked (no AsNoTracking): callers load a collection in order to change it, and EF must
        // see those changes. Owned items are included automatically.
        return db.Collections.FirstOrDefaultAsync(c => c.Id == id, ct);
    }

    public async Task AddAsync(Collection collection, CancellationToken ct)
    {
        db.Collections.Add(collection);
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "Collection {CollectionId} created for owner {OwnerId}",
            collection.Id,
            collection.OwnerId);
    }

    public async Task UpdateAsync(Collection collection, CancellationToken ct)
    {
        // A collection from GetByIdAsync is already tracked, so EF already knows what changed.
        // Only attach it if it came from somewhere else.
        if (db.Entry(collection).State == EntityState.Detached)
        {
            db.Collections.Update(collection);
        }

        // One SaveChanges = one transaction: the Version bump and the item insert/delete
        // succeed or fail together.
        await db.SaveChangesAsync(ct);
    }

    public async Task DeleteAsync(Collection collection, CancellationToken ct)
    {
        db.Collections.Remove(collection); // owned items are deleted with their owner
        await db.SaveChangesAsync(ct);

        logger.LogInformation("Collection {CollectionId} deleted", collection.Id);
    }
}
