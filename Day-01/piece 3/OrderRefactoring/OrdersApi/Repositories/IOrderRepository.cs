namespace LegacyShop;

/// <summary>
/// The data access OrderService needs, and nothing more. It is an interface so that unit tests
/// can substitute a small in-memory fake; production uses <see cref="OrderRepository"/>.
/// </summary>
public interface IOrderRepository
{
    Task<Customer?> GetCustomerAsync(int customerId, CancellationToken cancellationToken);

    /// <summary>
    /// Loads all requested products in one query. Products are tracked, so stock changes made to
    /// them are written by <see cref="SaveOrderAsync"/>. Ids that do not exist are simply missing.
    /// </summary>
    Task<List<Product>> GetProductsAsync(IReadOnlyCollection<int> productIds, CancellationToken cancellationToken);

    Task<int> CountOrdersAsync(CancellationToken cancellationToken);

    /// <summary>
    /// Saves the order, its items and the stock changes on the loaded products in a single
    /// transaction. Throws DbUpdateConcurrencyException if a product's stock changed since it was read.
    /// </summary>
    Task SaveOrderAsync(Order order, CancellationToken cancellationToken);
}
