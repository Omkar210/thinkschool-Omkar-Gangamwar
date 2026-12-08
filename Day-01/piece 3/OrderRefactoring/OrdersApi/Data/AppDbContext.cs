using Microsoft.EntityFrameworkCore;

namespace LegacyShop;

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
        // Optimistic concurrency: EF adds "AND Stock = <value we read>" to every UPDATE of a product.
        // If another request changed the stock in between, no row matches and SaveChanges throws
        // DbUpdateConcurrencyException instead of silently overselling.
        modelBuilder.Entity<Product>()
            .Property(product => product.Stock)
            .IsConcurrencyToken();

        // Last line of defence: the database itself refuses negative stock.
        modelBuilder.Entity<Product>()
            .ToTable(table => table.HasCheckConstraint("CK_Products_Stock_NonNegative", "\"Stock\" >= 0"));

        // Two orders must never share a number. A clash now fails loudly instead of being stored.
        modelBuilder.Entity<Order>()
            .HasIndex(order => order.OrderNumber)
            .IsUnique();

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
