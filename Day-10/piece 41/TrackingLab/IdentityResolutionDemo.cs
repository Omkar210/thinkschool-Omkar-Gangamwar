using Microsoft.EntityFrameworkCore;

namespace TrackingLab;

/// <summary>
/// Identity resolution: inside ONE DbContext, one database row is always ONE C# object.
/// The change tracker keeps a dictionary of (entity type, primary key) to object. When a query returns a row
/// whose key is already in that dictionary, EF Core hands back the object it already has.
/// </summary>
public static class IdentityResolutionDemo
{
    private const int QuoteId = 1;

    public static async Task RunAsync()
    {
        Checks.Section("Identity resolution");

        await TrackedQueryReturnsSameObjectAsync();
        await NoTrackingQueryReturnsNewObjectsAsync();
        await TrackedEditSurvivesReQueryAsync();
        await EachContextHasItsOwnObjectsAsync();
    }

    private static async Task TrackedQueryReturnsSameObjectAsync()
    {
        Console.WriteLine();
        Console.WriteLine("1. Tracking query, same row twice, one context");

        SqlCapture sql = new();
        await using LabDbContext context = LabDatabase.CreateContext(sql);

        Quote first = await context.Quotes.FirstAsync(q => q.Id == QuoteId);
        Quote second = await context.Quotes.FirstAsync(q => q.Id == QuoteId);

        Checks.Check(
            "both queries hit the database",
            sql.Count == 2,
            $"commands executed: {sql.Count} (identity resolution does not skip the query, it reuses the object)");

        // ReferenceEquals asks "is this the very same object in memory?", not "do the values match?".
        // The == operator on a class without an override does the same, but ReferenceEquals is explicit.
        Checks.Check(
            "the two results are the same object in memory",
            ReferenceEquals(first, second),
            $"ReferenceEquals = {ReferenceEquals(first, second)}");
    }

    private static async Task NoTrackingQueryReturnsNewObjectsAsync()
    {
        Console.WriteLine();
        Console.WriteLine("2. AsNoTracking query, same row twice, one context");

        await using LabDbContext context = LabDatabase.CreateContext();

        Quote first = await context.Quotes.AsNoTracking().FirstAsync(q => q.Id == QuoteId);
        Quote second = await context.Quotes.AsNoTracking().FirstAsync(q => q.Id == QuoteId);

        Checks.Check(
            "the two results are different objects",
            !ReferenceEquals(first, second),
            $"ReferenceEquals = {ReferenceEquals(first, second)}");

        Checks.Check(
            "but they hold the same values",
            first.Id == second.Id && first.Text == second.Text,
            $"Id {first.Id} and {second.Id}; Text equal = {first.Text == second.Text}");
    }

    private static async Task TrackedEditSurvivesReQueryAsync()
    {
        Console.WriteLine();
        Console.WriteLine("3. Unsaved edit, then query the same row again (the classic surprise)");

        await using LabDbContext context = LabDatabase.CreateContext();

        Quote tracked = await context.Quotes.FirstAsync(q => q.Id == QuoteId);
        string originalText = tracked.Text;
        tracked.Text = "EDITED IN MEMORY, NOT SAVED";

        // The database still holds the original text. A tracking query returns the row from the database,
        // but EF Core keeps the object it already has and does NOT overwrite your unsaved edit with the database value.
        Quote requeried = await context.Quotes.FirstAsync(q => q.Id == QuoteId);

        Checks.Check(
            "the re-query returns the same object, still carrying the unsaved edit",
            ReferenceEquals(tracked, requeried) && requeried.Text == "EDITED IN MEMORY, NOT SAVED",
            $"same object = {ReferenceEquals(tracked, requeried)}; Text starts with '{requeried.Text[..Math.Min(11, requeried.Text.Length)]}'");

        // Ask the database what it really holds, using a query that tracks nothing.
        string databaseText = await context.Quotes
            .AsNoTracking()
            .Where(q => q.Id == QuoteId)
            .Select(q => q.Text)
            .FirstAsync();

        Checks.Check(
            "the database still holds the original text (nothing was saved)",
            databaseText == originalText,
            $"database text equals original = {databaseText == originalText}");
    }

    private static async Task EachContextHasItsOwnObjectsAsync()
    {
        Console.WriteLine();
        Console.WriteLine("4. Tracking query, same row, two different contexts");

        await using LabDbContext firstContext = LabDatabase.CreateContext();
        await using LabDbContext secondContext = LabDatabase.CreateContext();

        Quote fromFirst = await firstContext.Quotes.FirstAsync(q => q.Id == QuoteId);
        Quote fromSecond = await secondContext.Quotes.FirstAsync(q => q.Id == QuoteId);

        Checks.Check(
            "identity is per context: two contexts give two objects",
            !ReferenceEquals(fromFirst, fromSecond),
            $"ReferenceEquals = {ReferenceEquals(fromFirst, fromSecond)}");
    }
}
