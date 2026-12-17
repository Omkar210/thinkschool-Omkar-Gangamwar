using Microsoft.EntityFrameworkCore;

namespace ProjectionLab;

public class LabDbContext : DbContext
{
    public LabDbContext(DbContextOptions<LabDbContext> options) : base(options)
    {
    }

    public DbSet<Author> Authors => Set<Author>();
    public DbSet<Quote> Quotes => Set<Quote>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Author>(entity =>
        {
            entity.ToTable("Authors");
            entity.Property(a => a.Name).HasMaxLength(100).IsRequired();
            entity.Property(a => a.Country).HasMaxLength(60).IsRequired();
            entity.Property(a => a.Biography).HasMaxLength(2000).IsRequired();
        });

        modelBuilder.Entity<Quote>(entity =>
        {
            entity.ToTable("Quotes");
            entity.Property(q => q.Text).HasMaxLength(500).IsRequired();
            entity.Property(q => q.Notes).HasMaxLength(2000).IsRequired();

            // Foreign key with a navigation property; EF Core also creates an index on AuthorId.
            entity.HasOne(q => q.Author)
                .WithMany()
                .HasForeignKey(q => q.AuthorId)
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
