using LegacyShop;

namespace OrdersApi.Tests.Unit;

/// <summary>
/// In-memory stand-in for the database. Only data access is faked; the business logic under
/// test (OrderService) runs for real. It also records what was saved so tests can assert on it.
/// </summary>
internal sealed class FakeOrderRepository : IOrderRepository
{
    public List<Customer> Customers { get; } = new();
    public List<Product> Products { get; } = new();
    public List<Order> SavedOrders { get; } = new();

    public Task<Customer?> GetCustomerAsync(int customerId, CancellationToken cancellationToken)
    {
        Customer? customer = Customers.FirstOrDefault(c => c.Id == customerId);
        return Task.FromResult(customer);
    }

    public Task<List<Product>> GetProductsAsync(IReadOnlyCollection<int> productIds, CancellationToken cancellationToken)
    {
        List<Product> found = Products.Where(p => productIds.Contains(p.Id)).ToList();
        return Task.FromResult(found);
    }

    public Task<int> CountOrdersAsync(CancellationToken cancellationToken)
    {
        return Task.FromResult(SavedOrders.Count);
    }

    public Task SaveOrderAsync(Order order, CancellationToken cancellationToken)
    {
        order.Id = SavedOrders.Count + 1; // what the database would do
        SavedOrders.Add(order);
        return Task.CompletedTask;
    }
}
