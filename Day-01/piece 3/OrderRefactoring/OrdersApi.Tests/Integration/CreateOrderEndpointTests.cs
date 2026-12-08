using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using LegacyShop;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace OrdersApi.Tests.Integration;

public sealed class CreateOrderEndpointTests : IDisposable
{
    // Seed data (AppDbContext.OnModelCreating): product 5 = "USB-C Dock", price 200.00, stock 5.
    private const int UsbCDockProductId = 5;
    private const int UsbCDockStock = 5;
    private const int ActiveCustomerId = 1;

    private readonly OrdersApiFactory _factory = new();

    [Fact]
    public async Task PostOrder_WhenQuantityEqualsAvailableStock_Returns201AndSellsOutProduct()
    {
        // Arrange: ask for exactly the units that are in stock (the off-by-one boundary).
        HttpClient client = _factory.CreateClient();
        var request = new
        {
            customerId = ActiveCustomerId,
            items = new[] { new { productId = UsbCDockProductId, quantity = UsbCDockStock } }
        };

        // Act
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/orders", request);

        // Assert: HTTP contract
        string body = await response.Content.ReadAsStringAsync();
        Assert.True(response.StatusCode == HttpStatusCode.Created,
            $"Expected 201 Created but got {(int)response.StatusCode}. Body: {body}");

        using JsonDocument json = JsonDocument.Parse(body);
        JsonElement root = json.RootElement;
        Assert.Equal(ActiveCustomerId, root.GetProperty("customerId").GetInt32());
        Assert.Equal(1000.00m, root.GetProperty("subtotal").GetDecimal()); // 5 x 200
        Assert.Equal(0.00m, root.GetProperty("discount").GetDecimal());    // below 5,000
        Assert.Equal(180.00m, root.GetProperty("tax").GetDecimal());       // 18% of 1,000
        Assert.Equal(1180.00m, root.GetProperty("total").GetDecimal());

        // Assert: the database really changed (stock went from 5 to 0, order saved with its line)
        using IServiceScope scope = _factory.Services.CreateScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        Product dock = await db.Products.AsNoTracking().SingleAsync(p => p.Id == UsbCDockProductId);
        Assert.Equal(0, dock.Stock);

        int orderId = root.GetProperty("orderId").GetInt32();
        int savedLines = await db.OrderItems.CountAsync(i => i.OrderId == orderId);
        Assert.Equal(1, savedLines);
    }

    public void Dispose() => _factory.Dispose();
}
