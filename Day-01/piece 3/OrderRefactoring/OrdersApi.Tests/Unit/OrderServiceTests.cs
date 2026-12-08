using LegacyShop;
using Microsoft.Extensions.Logging.Abstractions;

namespace OrdersApi.Tests.Unit;

public sealed class OrderServiceTests
{
    private const int ActiveCustomerId = 1;

    private readonly FakeOrderRepository _repository = new();
    private readonly OrderService _service;

    public OrderServiceTests()
    {
        _repository.Customers.Add(new Customer { Id = ActiveCustomerId, Name = "Asha Verma", IsActive = true });
        _repository.Products.Add(new Product { Id = 4, Name = "Laptop", Price = 1250.00m, Stock = 10 });
        _repository.Products.Add(new Product { Id = 5, Name = "USB-C Dock", Price = 200.00m, Stock = 5 });

        // NullLogger discards log messages; logging is not what these tests verify.
        _service = new OrderService(_repository, OrderValidationRules.CreateDefault(), NullLogger<OrderService>.Instance);
    }

    [Fact]
    public async Task CreateOrderAsync_WhenSubtotalIsExactlyDiscountThreshold_AppliesTenPercentDiscount()
    {
        // Arrange: 4 x 1,250 = 5,000, exactly the threshold ("at least 5,000" gets the discount).
        CreateOrderRequest request = OrderFor(ActiveCustomerId, (productId: 4, quantity: 4));

        // Act
        CreateOrderResult result = await _service.CreateOrderAsync(request, CancellationToken.None);

        // Assert
        Assert.Equal(CreateOrderStatus.Created, result.Status);
        Assert.NotNull(result.Order);
        Assert.Equal(5000.00m, result.Order.Subtotal);
        Assert.Equal(500.00m, result.Order.Discount);   // 10% of 5,000 (original code gave 0)
        Assert.Equal(810.00m, result.Order.Tax);        // 18% of 4,500
        Assert.Equal(5310.00m, result.Order.Total);     // original code charged 5,900
    }

    [Fact]
    public async Task CreateOrderAsync_WhenProductDoesNotExist_ReturnsProductNotFoundAndSavesNothing()
    {
        // Arrange: product 999 is not in the repository (original code: NullReferenceException -> 500).
        CreateOrderRequest request = OrderFor(ActiveCustomerId, (productId: 999, quantity: 1));

        // Act
        CreateOrderResult result = await _service.CreateOrderAsync(request, CancellationToken.None);

        // Assert
        Assert.Equal(CreateOrderStatus.ProductNotFound, result.Status);
        Assert.Contains("999", result.ErrorMessage);
        Assert.Empty(_repository.SavedOrders);
    }

    [Fact]
    public async Task CreateOrderAsync_WhenSameProductOnTwoLinesExceedsStock_ReturnsStockConflictAndLeavesStockUnchanged()
    {
        // Arrange: 3 + 3 = 6 docks requested, only 5 in stock. Each line alone fits (3 <= 5),
        // which is how the original code let this through and oversold.
        CreateOrderRequest request = OrderFor(ActiveCustomerId, (productId: 5, quantity: 3), (productId: 5, quantity: 3));

        // Act
        CreateOrderResult result = await _service.CreateOrderAsync(request, CancellationToken.None);

        // Assert
        Assert.Equal(CreateOrderStatus.StockConflict, result.Status);
        Assert.Empty(_repository.SavedOrders);
        Product dock = _repository.Products.Single(p => p.Id == 5);
        Assert.Equal(5, dock.Stock);
    }

    private static CreateOrderRequest OrderFor(int customerId, params (int productId, int quantity)[] lines)
    {
        var items = new List<CreateOrderItemRequest?>();
        foreach ((int productId, int quantity) in lines)
        {
            items.Add(new CreateOrderItemRequest { ProductId = productId, Quantity = quantity });
        }

        return new CreateOrderRequest { CustomerId = customerId, Items = items };
    }
}
