using Microsoft.EntityFrameworkCore;

namespace LegacyShop;

/// <summary>EF Core implementation of <see cref="IOrderRepository"/>. No business rules live here.</summary>
public sealed class OrderRepository : IOrderRepository
{
    private readonly AppDbContext _db;

    public OrderRepository(AppDbContext db)
    {
        _db = db;
    }

    public async Task<Customer?> GetCustomerAsync(int customerId, CancellationToken cancellationToken)
    {
        // Read-only: AsNoTracking skips change-tracking overhead.
        return await _db.Customers
            .AsNoTracking()
            .FirstOrDefaultAsync(customer => customer.Id == customerId, cancellationToken);
    }

    public async Task<List<Product>> GetProductsAsync(IReadOnlyCollection<int> productIds, CancellationToken cancellationToken)
    {
        // One round trip: SELECT ... FROM Products WHERE Id IN (...).
        // Tracked on purpose, because the service decrements Stock on these objects.
        return await _db.Products
            .Where(product => productIds.Contains(product.Id))
            .ToListAsync(cancellationToken);
    }

    public async Task<int> CountOrdersAsync(CancellationToken cancellationToken)
    {
        // SELECT COUNT(*) — the original loaded every order into memory to count them.
        return await _db.Orders.CountAsync(cancellationToken);
    }

    public async Task SaveOrderAsync(Order order, CancellationToken cancellationToken)
    {
        _db.Orders.Add(order);

        // One SaveChanges = one database transaction: the order row, its item rows and the
        // product stock updates are committed together, or none of them are.
        await _db.SaveChangesAsync(cancellationToken);
    }
}
