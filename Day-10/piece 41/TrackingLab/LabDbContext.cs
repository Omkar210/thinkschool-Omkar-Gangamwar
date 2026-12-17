using Microsoft.EntityFrameworkCore;

namespace TrackingLab;

/// <summary>
/// The DbContext is EF Core's unit of work. It owns the change tracker. One DbContext instance
/// = one tracker, so the tracked entities live and die with the context.
/// This is why a web app creates a new DbContext per HTTP request (scoped lifetime).
/// </summary>
public class LabDbContext : DbContext
{
    public LabDbContext(DbContextOptions<LabDbContext> options)
        : base(options)
    {
    }

    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Quote>(quote =>
        {
            quote.ToTable("Quotes");
            quote.Property(q => q.Text).HasMaxLength(500).IsRequired();
            quote.Property(q => q.Author).HasMaxLength(100).IsRequired();
        });
    }
}
