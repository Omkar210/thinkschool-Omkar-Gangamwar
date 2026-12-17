using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace TrackingLab;

/// <summary>
/// Creates DbContext objects and seeds the scratch database.
/// The connection string comes from the TRACKINGLAB_CONNECTION environment variable and is never
/// written in source code: a connection string carries a password.
/// </summary>
public static class LabDatabase
{
    public const string ConnectionVariableName = "TRACKINGLAB_CONNECTION";

    public const int SeedRowCount = 10_000;

    /// <param name="sqlCapture">
    /// Optional. When given, the SQL text of every command this context runs is recorded in it.
    /// Logging has its own cost, so the measurement phase passes null.
    /// </param>
    public static LabDbContext CreateContext(SqlCapture? sqlCapture = null)
    {
        string? connectionString = Environment.GetEnvironmentVariable(ConnectionVariableName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                $"Set the {ConnectionVariableName} environment variable first (see the README).");
        }

        DbContextOptionsBuilder<LabDbContext> builder = new DbContextOptionsBuilder<LabDbContext>()
            .UseSqlServer(connectionString);

        if (sqlCapture is not null)
        {
            // Only the "command executed" event, at Information level: one message per SQL command.
            builder.LogTo(
                sqlCapture.Record,
                new[] { RelationalEventId.CommandExecuted },
                LogLevel.Information);
        }

        return new LabDbContext(builder.Options);
    }

    /// <summary>
    /// Drops and recreates the scratch database, then inserts SeedRowCount rows.
    /// EnsureCreated builds the table from the model. There are no migrations here on purpose:
    /// this is a throwaway lab database, not a schema anyone deploys.
    /// </summary>
    public static async Task SeedAsync()
    {
        await using LabDbContext context = CreateContext();

        await context.Database.EnsureDeletedAsync();
        await context.Database.EnsureCreatedAsync();

        // A fixed seed (42) makes the data identical on every run, so measurements are comparable.
        Random random = new(42);
        DateTime start = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        List<Quote> quotes = new(SeedRowCount);
        for (int i = 1; i <= SeedRowCount; i++)
        {
            quotes.Add(new Quote
            {
                // About 150 characters, so a row is a realistic size and the cost is not hidden by tiny rows.
                Text = $"Quote number {i}: " + new string((char)('a' + (i % 26)), 120),
                Author = $"Author {random.Next(1, 501):D3}",
                OwnerId = random.Next(1, 51),
                CreatedAtUtc = start.AddMinutes(i),
                IsDeleted = false
            });
        }

        // AddRange tracks all 10,000 entities, then SaveChanges sends them in batches.
        context.Quotes.AddRange(quotes);
        await context.SaveChangesAsync();
    }

    public static async Task<int> CountRowsAsync()
    {
        await using LabDbContext context = CreateContext();

        // AsNoTracking here because we only count: nothing needs to be tracked. (The theme of the lab.)
        return await context.Quotes.AsNoTracking().CountAsync();
    }
}
