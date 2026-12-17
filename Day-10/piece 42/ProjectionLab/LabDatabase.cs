using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace ProjectionLab;

/// <summary>Creates contexts and seeds the throwaway lab database.</summary>
public static class LabDatabase
{
    public const string ConnectionVariableName = "PROJECTIONLAB_CONNECTION";
    public const int AuthorCount = 500;
    public const int QuoteCount = 10_000;

    /// <summary>
    /// Creates a context. When sqlCapture is given, every executed command is recorded (that is the "log the SQL" part).
    /// sensitiveDataLogging adds parameter VALUES to the log. Use it in development only: values can be personal data.
    /// </summary>
    public static LabDbContext CreateContext(SqlCapture? sqlCapture = null, bool sensitiveDataLogging = false)
    {
        string? connectionString = Environment.GetEnvironmentVariable(ConnectionVariableName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Set the {ConnectionVariableName} environment variable to a SQL Server connection string. See README.");
        }

        DbContextOptionsBuilder<LabDbContext> builder = new DbContextOptionsBuilder<LabDbContext>()
            .UseSqlServer(connectionString);

        if (sqlCapture != null)
        {
            // Only the CommandExecuted event: one log message per SQL command that ran.
            builder.LogTo(
                sqlCapture.Record,
                new[] { RelationalEventId.CommandExecuted },
                LogLevel.Information);
        }

        if (sensitiveDataLogging)
        {
            builder.EnableSensitiveDataLogging();
        }

        return new LabDbContext(builder.Options);
    }

    /// <summary>Drops and recreates the database, then inserts 500 authors and 10,000 quotes. Deterministic (Random(42)).</summary>
    public static async Task SeedAsync()
    {
        using LabDbContext context = CreateContext();

        // EnsureDeleted/EnsureCreated instead of migrations: the lab database is throwaway.
        await context.Database.EnsureDeletedAsync();
        await context.Database.EnsureCreatedAsync();

        Random random = new Random(42);

        List<Author> authors = new();
        for (int i = 1; i <= AuthorCount; i++)
        {
            authors.Add(new Author
            {
                Name = $"Author {i:D3}",
                Country = $"Country {i % 40}",
                Biography = RandomLetters(random, 600)
            });
        }

        context.Authors.AddRange(authors);
        await context.SaveChangesAsync();

        // Author ids are 1..500 because the table was just created and the ids are inserted in order.
        List<Quote> quotes = new();
        DateTime start = new DateTime(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        for (int i = 1; i <= QuoteCount; i++)
        {
            quotes.Add(new Quote
            {
                Text = $"Quote number {i}: " + RandomLetters(random, 120),
                Notes = RandomLetters(random, 400),
                AuthorId = random.Next(1, AuthorCount + 1),
                OwnerId = random.Next(1, 51),
                CreatedAtUtc = start.AddMinutes(i),
                IsDeleted = false
            });
        }

        context.Quotes.AddRange(quotes);
        await context.SaveChangesAsync();
    }

    public static async Task<(int Authors, int Quotes)> CountRowsAsync()
    {
        using LabDbContext context = CreateContext();
        int authors = await context.Authors.AsNoTracking().CountAsync();
        int quotes = await context.Quotes.AsNoTracking().CountAsync();
        return (authors, quotes);
    }

    private static string RandomLetters(Random random, int length)
    {
        char[] letters = new char[length];
        for (int i = 0; i < length; i++)
        {
            letters[i] = (char)('a' + random.Next(26));
        }

        return new string(letters);
    }
}
