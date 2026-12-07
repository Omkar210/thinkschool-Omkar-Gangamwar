using Microsoft.EntityFrameworkCore;

namespace LegacyShop;

public class Customer
{
    public int Id { get; set; }
    public string Name { get; set; }
    public string Email { get; set; }
    public bool IsActive { get; set; }
}

public class Product
{
    public int Id { get; set; }
    public string Name { get; set; }
    public decimal Price { get; set; }
    public int Stock { get; set; }
}

public class Order
{
    public int Id { get; set; }
    public string OrderNumber { get; set; }
    public int CustomerId { get; set; }
    public DateTime CreatedAt { get; set; }
    public decimal Subtotal { get; set; }
    public decimal Discount { get; set; }
    public decimal Tax { get; set; }
    public decimal Total { get; set; }
    public string Status { get; set; }
    public List<OrderItem> Items { get; set; } = new List<OrderItem>();
}

public class OrderItem
{
    public int Id { get; set; }
    public int OrderId { get; set; }
    public int ProductId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal LineTotal { get; set; }
}

public class CreateOrderRequest
{
    public int CustomerId { get; set; }
    public List<CreateOrderItemRequest> Items { get; set; }
}

public class CreateOrderItemRequest
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}

public class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Customer> Customers { get; set; }
    public DbSet<Product> Products { get; set; }
    public DbSet<Order> Orders { get; set; }
    public DbSet<OrderItem> OrderItems { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Customer>().HasData(
            new Customer { Id = 1, Name = "Asha Verma", Email = "asha.verma@example.com", IsActive = true },
            new Customer { Id = 2, Name = "Rohan Mehta", Email = "rohan.mehta@example.com", IsActive = true },
            new Customer { Id = 3, Name = "Dormant Account", Email = "dormant@example.com", IsActive = false }
        );

        modelBuilder.Entity<Product>().HasData(
            new Product { Id = 1, Name = "Wireless Mouse", Price = 25.00m, Stock = 100 },
            new Product { Id = 2, Name = "Mechanical Keyboard", Price = 120.00m, Stock = 50 },
            new Product { Id = 3, Name = "27-inch Monitor", Price = 350.00m, Stock = 20 },
            new Product { Id = 4, Name = "Laptop", Price = 1250.00m, Stock = 10 },
            new Product { Id = 5, Name = "USB-C Dock", Price = 200.00m, Stock = 5 },
            new Product { Id = 6, Name = "Webcam", Price = 80.00m, Stock = 0 }
        );
    }
}
