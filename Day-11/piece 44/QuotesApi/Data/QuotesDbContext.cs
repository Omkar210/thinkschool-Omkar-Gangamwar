using QuotesApi.Domain;
using QuotesApi.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace QuotesApi.Data;

public class QuotesDbContext(
    DbContextOptions<QuotesDbContext> options)
    : DbContext(options)
{
    public DbSet<Quote> Quotes => Set<Quote>();

    // Only the aggregate root gets a DbSet. There is deliberately no DbSet<CollectionItem>:
    // items can only be reached (and changed) through their Collection.
    public DbSet<Collection> Collections => Set<Collection>();

    public DbSet<User> Users => Set<User>();
    public DbSet<RefreshToken> RefreshTokens => Set<RefreshToken>();

    /// <summary>
    /// Every DateTime in this app is UTC (IClock.UtcNow), but a datetime2 column stores no time
    /// zone, so EF Core reads values back with Kind = Unspecified. ASP.NET Core then writes them to
    /// JSON without a "Z", and a client reads 09:00 UTC as 09:00 in its own time zone.
    /// This marks every DateTime (and DateTime?) read from the database as UTC again. Found by
    /// SqlServerBehaviourTests; earlier pieces had the same bug on SQLite.
    /// </summary>
    protected override void ConfigureConventions(ModelConfigurationBuilder configurationBuilder)
    {
        configurationBuilder.Properties<DateTime>().HaveConversion<UtcDateTimeConverter>();
        configurationBuilder.Properties<DateTime?>().HaveConversion<UtcDateTimeConverter>();
    }

    private sealed class UtcDateTimeConverter() : ValueConverter<DateTime, DateTime>(
        // Writing: a Local time is converted; anything else is already UTC by this app's rule.
        toDatabase => toDatabase.Kind == DateTimeKind.Local ? toDatabase.ToUniversalTime() : toDatabase,
        // Reading: same instant, now labelled UTC.
        fromDatabase => DateTime.SpecifyKind(fromDatabase, DateTimeKind.Utc));

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<User>(user =>
        {
            user.ToTable("Users");
            user.HasKey(u => u.Id);
            user.Property(u => u.Email).HasMaxLength(User.EmailMaxLength).IsRequired();
            user.Property(u => u.PasswordHash).IsRequired();

            // One account per email. Emails are stored lower-case, so this is case-insensitive.
            user.HasIndex(u => u.Email).IsUnique();
        });

        modelBuilder.Entity<RefreshToken>(token =>
        {
            token.ToTable("RefreshTokens");
            token.HasKey(t => t.Id);
            // SHA-256 as hex is always 64 characters (TokenService.HashRefreshToken).
            token.Property(t => t.TokenHash).HasMaxLength(64).IsRequired();
            token.Property(t => t.ExpiresAtUtc).IsRequired();
            token.Property(t => t.FamilyId).IsRequired();
            token.Property(t => t.ReplacedByTokenHash).HasMaxLength(64);

            // Two requests refreshing the same token at once: both read RevokedAtUtc = null, but
            // only the first UPDATE ... WHERE RevokedAtUtc IS NULL succeeds. The second gets a
            // DbUpdateConcurrencyException instead of minting a second valid child token.
            token.Property(t => t.RevokedAtUtc).IsConcurrencyToken();

            // Refresh and logout look tokens up by hash.
            token.HasIndex(t => t.TokenHash).IsUnique();

            // Reuse detection loads every token in a family.
            token.HasIndex(t => t.FamilyId);

            // Deleting a user deletes their refresh tokens.
            token.HasOne<User>().WithMany().HasForeignKey(t => t.UserId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<Quote>(quote =>
        {
            quote.ToTable("Quotes");
            quote.HasKey(q => q.Id);

            // Author and Text are get-only, so they must be mapped explicitly; EF fills them
            // through their compiler-generated backing fields.
            // The same limits Quote.Create enforces, also as column sizes: the database is the
            // last line of defence if a row is ever written without going through Quote.Create.
            quote.Property(q => q.Author).HasMaxLength(Quote.AuthorMaxLength).IsRequired();
            quote.Property(q => q.Text).HasMaxLength(Quote.TextMaxLength).IsRequired();
            quote.Property(q => q.IsDeleted).IsRequired();

            // Nullable: rows created before owners were recorded have none. Get-only, so it is
            // mapped explicitly like Author and Text.
            quote.Property(q => q.OwnerId).HasMaxLength(Quote.OwnerIdMaxLength);

            // Every query on Quotes gets "WHERE NOT IsDeleted" added automatically, so a deleted
            // quote can't leak out of a new query someone writes later.
            quote.HasQueryFilter(q => !q.IsDeleted);

            // Day 11: finding one author's quotes used to read the whole table (a clustered index
            // scan, 8,787 pages for 100 rows). Author first because queries filter on it with =;
            // IsDeleted second because the query filter above adds "IsDeleted = 0" to every query.
            //
            // Day 11 part 2: the author list and per-author quotes endpoint also needs Text. With
            // only the two key columns, SQL Server ignored this index for the one-query statement
            // (5,000 key lookups cost more than one scan). INCLUDE (Text) stores a copy of Text in
            // the index so the query is answered from the index alone ("covering index").
            quote.HasIndex(q => new { q.Author, q.IsDeleted })
                .IncludeProperties(q => q.Text);
        });

        modelBuilder.Entity<Collection>(collection =>
        {
            collection.ToTable("Collections");
            collection.HasKey(c => c.Id);

            collection.Property(c => c.Name)
                .HasMaxLength(Collection.NameMaxLength)
                .IsRequired();

            collection.Property(c => c.OwnerId)
                .HasMaxLength(Collection.OwnerIdMaxLength)
                .IsRequired();

            // Optimistic concurrency: UPDATE ... WHERE Id = @id AND Version = @versionWeLoaded.
            collection.Property(c => c.Version).IsConcurrencyToken();

            // Owned type: CollectionItem has no identity in the domain and no DbSet. EF stores it
            // in its own table and loads it automatically with its Collection.
            collection.OwnsMany(c => c.Items, item =>
            {
                item.ToTable("CollectionItems");
                item.WithOwner().HasForeignKey("CollectionId");

                // A table row still needs a primary key; it lives only in the database (shadow
                // property), never in the CollectionItem class.
                item.Property<int>("Id");
                item.HasKey("Id");

                item.Property(i => i.QuoteId).IsRequired();
                item.Property(i => i.AddedAt).IsRequired();

                // Backstop for the "no duplicate QuoteIds" rule if two writers ever race.
                item.HasIndex("CollectionId", nameof(CollectionItem.QuoteId)).IsUnique();
            });

            // Read and write the private _items field, never the read-only Items property.
            collection.Navigation(c => c.Items).UsePropertyAccessMode(PropertyAccessMode.Field);
        });
    }
}
