using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace TrackingLab;

/// <summary>
/// When is an entity tracked, what does the tracker do with a change, and what happens to an entity
/// that is NOT tracked. Every edit runs inside a transaction that is rolled back, so the data is the same afterwards.
/// </summary>
public static class TrackedVsNotTrackedDemo
{
    public static async Task RunAsync()
    {
        Checks.Section("Tracked vs not tracked");

        await WhatIsTrackedAsync();
        await EditsInsideRolledBackTransactionAsync();
    }

    private static async Task WhatIsTrackedAsync()
    {
        Console.WriteLine();
        Console.WriteLine("1. What ends up in the change tracker after a query");

        // Default behaviour: every entity the query returns is tracked, in state Unchanged.
        await using (LabDbContext context = LabDatabase.CreateContext())
        {
            List<Quote> quotes = await context.Quotes.Where(q => q.Id <= 100).ToListAsync();
            List<EntityEntry<Quote>> entries = context.ChangeTracker.Entries<Quote>().ToList();
            bool allUnchanged = entries.All(e => e.State == EntityState.Unchanged);

            Checks.Check(
                "tracking query: 100 rows read, 100 tracked, all Unchanged",
                quotes.Count == 100 && entries.Count == 100 && allUnchanged,
                $"rows {quotes.Count}, tracked {entries.Count}, all Unchanged = {allUnchanged}");
        }

        await using (LabDbContext context = LabDatabase.CreateContext())
        {
            List<Quote> quotes = await context.Quotes.AsNoTracking().Where(q => q.Id <= 100).ToListAsync();
            int tracked = context.ChangeTracker.Entries().Count();

            Checks.Check(
                "AsNoTracking query: 100 rows read, 0 tracked",
                quotes.Count == 100 && tracked == 0,
                $"rows {quotes.Count}, tracked {tracked}");
        }

        // A projection (Select into a new shape) is not an entity, so there is nothing to track.
        // This is the other way to avoid tracking: ask only for the columns you need.
        await using (LabDbContext context = LabDatabase.CreateContext())
        {
            var projected = await context.Quotes
                .Where(q => q.Id <= 100)
                .Select(q => new { q.Id, q.Author })
                .ToListAsync();
            int tracked = context.ChangeTracker.Entries().Count();

            Checks.Check(
                "projection to an anonymous type: 100 rows read, 0 tracked",
                projected.Count == 100 && tracked == 0,
                $"rows {projected.Count}, tracked {tracked}");
        }
    }

    private static async Task EditsInsideRolledBackTransactionAsync()
    {
        Console.WriteLine();
        Console.WriteLine("2. Editing: tracked, untracked, Attach and Update (all rolled back at the end)");

        SqlCapture sql = new();
        await using LabDbContext context = LabDatabase.CreateContext(sql);
        await using var transaction = await context.Database.BeginTransactionAsync();

        // Remember the real text of the rows we will touch, to prove at the end that nothing was kept.
        Dictionary<int, string> originalTexts = await context.Quotes
            .AsNoTracking()
            .Where(q => q.Id >= 2 && q.Id <= 5)
            .ToDictionaryAsync(q => q.Id, q => q.Text);

        // ---- A. Tracked entity: the tracker finds the change and updates only the changed column.
        Console.WriteLine();
        Console.WriteLine("   A. Tracked entity, change one property");

        Quote tracked = await context.Quotes.FirstAsync(q => q.Id == 2);
        tracked.Text = "Edited by the lab (tracked)";

        // DetectChanges compares each property with the snapshot taken at load time.
        // SaveChanges and ChangeTracker.Entries() call it for you; we call it so the state is visible first.
        context.ChangeTracker.DetectChanges();
        EntityEntry<Quote> trackedEntry = context.Entry(tracked);

        Checks.Check(
            "state becomes Modified; only Text is flagged, Author is not",
            trackedEntry.State == EntityState.Modified
                && trackedEntry.Property(q => q.Text).IsModified
                && !trackedEntry.Property(q => q.Author).IsModified,
            $"state {trackedEntry.State}, Text modified {trackedEntry.Property(q => q.Text).IsModified}, Author modified {trackedEntry.Property(q => q.Author).IsModified}");

        sql.Clear();
        int rowsSaved = await context.SaveChangesAsync();
        string? trackedUpdate = sql.LastCommandContaining("UPDATE");

        Checks.Check(
            "SaveChanges writes 1 row with an UPDATE that sets only [Text]",
            rowsSaved == 1 && trackedUpdate is not null
                && trackedUpdate.Contains("[Text]") && !trackedUpdate.Contains("[Author]"),
            $"rows saved {rowsSaved}; UPDATE mentions [Text] = {trackedUpdate?.Contains("[Text]")}, [Author] = {trackedUpdate?.Contains("[Author]")}");

        Checks.Check(
            "after SaveChanges the entity is Unchanged again",
            context.Entry(tracked).State == EntityState.Unchanged,
            $"state {context.Entry(tracked).State}");

        // ---- B. Not tracked: the context does not know the entity exists, so an edit is silently lost.
        Console.WriteLine();
        Console.WriteLine("   B. AsNoTracking entity, change a property, call SaveChanges");

        Quote detached = await context.Quotes.AsNoTracking().FirstAsync(q => q.Id == 3);
        detached.Text = "Edited by the lab (not tracked)";

        sql.Clear();
        int rowsSavedDetached = await context.SaveChangesAsync();
        string textInDatabase = await context.Quotes
            .AsNoTracking()
            .Where(q => q.Id == 3)
            .Select(q => q.Text)
            .FirstAsync();

        Checks.Check(
            "SaveChanges returns 0 and sends no UPDATE: the edit is silently lost",
            rowsSavedDetached == 0 && sql.LastCommandContaining("UPDATE") is null
                && textInDatabase == originalTexts[3],
            $"rows saved {rowsSavedDetached}; UPDATE sent = {sql.LastCommandContaining("UPDATE") is not null}; database text unchanged = {textInDatabase == originalTexts[3]}");

        // ---- C. Attach: hand an untracked entity to the tracker, THEN edit it. Only the edit is written.
        Console.WriteLine();
        Console.WriteLine("   C. Attach an untracked entity, then change a property");

        Quote toAttach = await context.Quotes.AsNoTracking().FirstAsync(q => q.Id == 4);
        context.Attach(toAttach);                    // tracked now, state Unchanged, snapshot = current values
        toAttach.Text = "Edited by the lab (after Attach)";
        context.ChangeTracker.DetectChanges();
        EntityEntry<Quote> attachedEntry = context.Entry(toAttach);

        sql.Clear();
        int rowsSavedAttach = await context.SaveChangesAsync();
        string? attachUpdate = sql.LastCommandContaining("UPDATE");

        Checks.Check(
            "Attach then edit: 1 row saved, UPDATE sets only [Text]",
            rowsSavedAttach == 1 && attachUpdate is not null
                && attachUpdate.Contains("[Text]") && !attachUpdate.Contains("[Author]"),
            $"rows saved {rowsSavedAttach}; UPDATE mentions [Text] = {attachUpdate?.Contains("[Text]")}, [Author] = {attachUpdate?.Contains("[Author]")}");

        // ---- D. Update(): "I do not know what changed, write everything". Works, but sends every column.
        Console.WriteLine();
        Console.WriteLine("   D. Update() on an untracked entity");

        Quote toUpdate = await context.Quotes.AsNoTracking().FirstAsync(q => q.Id == 5);
        toUpdate.Text = "Edited by the lab (via Update)";
        context.Quotes.Update(toUpdate);             // state Modified, ALL properties flagged

        sql.Clear();
        int rowsSavedUpdate = await context.SaveChangesAsync();
        string? updateCommand = sql.LastCommandContaining("UPDATE");

        Checks.Check(
            "Update(): 1 row saved, UPDATE sets [Text] AND [Author] AND [OwnerId] (every column)",
            rowsSavedUpdate == 1 && updateCommand is not null
                && updateCommand.Contains("[Text]") && updateCommand.Contains("[Author]")
                && updateCommand.Contains("[OwnerId]"),
            $"rows saved {rowsSavedUpdate}; UPDATE mentions [Text] = {updateCommand?.Contains("[Text]")}, [Author] = {updateCommand?.Contains("[Author]")}, [OwnerId] = {updateCommand?.Contains("[OwnerId]")}");

        // ---- Roll everything back, then prove the data is exactly as before.
        await transaction.RollbackAsync();

        await using LabDbContext verifyContext = LabDatabase.CreateContext();
        Dictionary<int, string> afterTexts = await verifyContext.Quotes
            .AsNoTracking()
            .Where(q => q.Id >= 2 && q.Id <= 5)
            .ToDictionaryAsync(q => q.Id, q => q.Text);

        bool dataUnchanged = originalTexts.All(pair => afterTexts[pair.Key] == pair.Value);
        Checks.Check(
            "transaction rolled back: the four edited rows are back to their original text",
            dataUnchanged,
            $"rows compared {originalTexts.Count}, all equal = {dataUnchanged}");
    }
}
