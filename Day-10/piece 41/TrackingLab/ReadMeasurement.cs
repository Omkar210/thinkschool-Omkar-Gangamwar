using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace TrackingLab;

/// <summary>
/// Measures reading all 10,000 rows with and without change tracking.
///
/// What is measured, per run:
///   - wall-clock time of: create a DbContext, run the query, materialize the list
///     (a web request does exactly this; the DbContext is created per request)
///   - bytes allocated on the managed heap (GC.GetTotalAllocatedBytes, precise)
///   - how many garbage collections happened (generation 0, 1 and 2)
///
/// How it tries to be fair:
///   - Release build only matters: the program prints a warning in a Debug build.
///   - Warm-up runs first (JIT compilation, EF Core model building, connection pool, query plan cache).
///   - The three variants are interleaved in rotating order, so a slow moment on the machine hits all of them.
///   - A full GC before each run, so one run's garbage is not charged to the next.
///   - Synchronous ToList() on purpose: async continuations may hop threads and make allocation counts noisier.
///   - The median is reported, not the average: one slow outlier cannot move it.
/// </summary>
public static class ReadMeasurement
{
    private const int WarmupRuns = 3;
    private const int MeasuredRuns = 20;
    private const int RetainedMemoryRuns = 5;

    private sealed record Variant(string Name, Func<LabDbContext, List<Quote>> Read);

    private sealed record Sample(
        double Milliseconds,
        long AllocatedBytes,
        int Gen0Collections,
        int Gen1Collections,
        int Gen2Collections,
        int Rows,
        int TrackedEntities);

    private static readonly Variant[] Variants =
    {
        new("Tracking (default)", context => context.Quotes.ToList()),
        new("AsNoTracking", context => context.Quotes.AsNoTracking().ToList()),
        new("AsNoTrackingWithIdentityResolution", context => context.Quotes.AsNoTrackingWithIdentityResolution().ToList())
    };

    public static void Run()
    {
        Checks.Section("10,000-row read: tracking vs AsNoTracking");

#if DEBUG
        Console.WriteLine("  WARNING: this is a Debug build. Run with: dotnet run -c Release -- measure");
#endif

        CheckAllVariantsSendTheSameSql();

        Console.WriteLine();
        Console.WriteLine($"  Warming up ({WarmupRuns} runs per variant, not measured)...");
        foreach (Variant variant in Variants)
        {
            for (int i = 0; i < WarmupRuns; i++)
            {
                RunOnce(variant);
            }
        }

        Console.WriteLine($"  Measuring ({MeasuredRuns} runs per variant, interleaved)...");
        Dictionary<string, List<Sample>> samples = Variants.ToDictionary(v => v.Name, _ => new List<Sample>());

        for (int run = 0; run < MeasuredRuns; run++)
        {
            // Rotate the starting variant each run: run 0 starts with variant 0, run 1 with variant 1, and so on.
            for (int offset = 0; offset < Variants.Length; offset++)
            {
                Variant variant = Variants[(run + offset) % Variants.Length];
                samples[variant.Name].Add(RunOnce(variant));
            }
        }

        PrintTable(samples);
        CheckClaims(samples);
        MeasureRetainedMemory();
    }

    /// <summary>
    /// The three variants must send the same SQL, otherwise the comparison would not be about tracking.
    /// Tracking is client-side work after the rows arrive; it changes nothing in the query.
    /// </summary>
    private static void CheckAllVariantsSendTheSameSql()
    {
        List<string> sqlTexts = new();

        foreach (Variant variant in Variants)
        {
            SqlCapture sql = new();
            using LabDbContext context = LabDatabase.CreateContext(sql);
            variant.Read(context);

            // The logged message has a header line (log level and time), a line "Executed DbCommand (12ms) [...]",
            // and then the SQL. The time and the duration change on every run, so keep only the SQL lines.
            string message = sql.Commands[0];
            IEnumerable<string> sqlLines = message
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0
                    && !line.StartsWith("info:", StringComparison.OrdinalIgnoreCase)
                    && !line.Contains("Executed DbCommand", StringComparison.Ordinal));
            sqlTexts.Add(string.Join(' ', sqlLines));
        }

        bool allSame = sqlTexts.All(text => text == sqlTexts[0]);
        Checks.Check(
            "all three variants send identical SQL",
            allSame,
            $"SQL: {sqlTexts[0]}");
    }

    private static Sample RunOnce(Variant variant)
    {
        // A full collection first, so garbage from the previous run is not counted against this one.
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        int gen0Before = GC.CollectionCount(0);
        int gen1Before = GC.CollectionCount(1);
        int gen2Before = GC.CollectionCount(2);
        long allocatedBefore = GC.GetTotalAllocatedBytes(precise: true);

        Stopwatch stopwatch = Stopwatch.StartNew();

        using LabDbContext context = LabDatabase.CreateContext();
        List<Quote> rows = variant.Read(context);

        stopwatch.Stop();
        long allocatedAfter = GC.GetTotalAllocatedBytes(precise: true);
        int gen0After = GC.CollectionCount(0);
        int gen1After = GC.CollectionCount(1);
        int gen2After = GC.CollectionCount(2);

        // Counting the tracker's entries runs DetectChanges, which costs time and memory.
        // That is why it happens only after the clock and the allocation counter were read.
        int tracked = context.ChangeTracker.Entries().Count();

        return new Sample(
            stopwatch.Elapsed.TotalMilliseconds,
            allocatedAfter - allocatedBefore,
            gen0After - gen0Before,
            gen1After - gen1Before,
            gen2After - gen2Before,
            rows.Count,
            tracked);
    }

    private static void PrintTable(Dictionary<string, List<Sample>> samples)
    {
        Console.WriteLine();
        Console.WriteLine($"  Results: median of {MeasuredRuns} runs (min to max for time), 10,000 rows per run");
        Console.WriteLine();
        Console.WriteLine("  {0,-36} {1,9} {2,17} {3,12} {4,5} {5,5} {6,5} {7,8}",
            "variant", "time ms", "time min-max ms", "allocated MB", "gen0", "gen1", "gen2", "tracked");

        foreach (Variant variant in Variants)
        {
            List<Sample> list = samples[variant.Name];
            double medianTime = Median(list.Select(s => s.Milliseconds));
            double minTime = list.Min(s => s.Milliseconds);
            double maxTime = list.Max(s => s.Milliseconds);
            double medianMegabytes = Median(list.Select(s => s.AllocatedBytes / (1024.0 * 1024.0)));

            Console.WriteLine("  {0,-36} {1,9:F1} {2,17} {3,12:F2} {4,5:F0} {5,5:F0} {6,5:F0} {7,8}",
                variant.Name,
                medianTime,
                $"{minTime:F1}-{maxTime:F1}",
                medianMegabytes,
                Median(list.Select(s => (double)s.Gen0Collections)),
                Median(list.Select(s => (double)s.Gen1Collections)),
                Median(list.Select(s => (double)s.Gen2Collections)),
                list[0].TrackedEntities);
        }

        double trackingTime = Median(samples[Variants[0].Name].Select(s => s.Milliseconds));
        double trackingBytes = Median(samples[Variants[0].Name].Select(s => (double)s.AllocatedBytes));

        Console.WriteLine();
        foreach (Variant variant in Variants.Skip(1))
        {
            double time = Median(samples[variant.Name].Select(s => s.Milliseconds));
            double bytes = Median(samples[variant.Name].Select(s => (double)s.AllocatedBytes));
            Console.WriteLine(
                $"  {variant.Name} vs tracking: time {time / trackingTime * 100:F0}% of tracking, allocations {bytes / trackingBytes * 100:F0}% of tracking");
        }
    }

    private static void CheckClaims(Dictionary<string, List<Sample>> samples)
    {
        Console.WriteLine();

        bool everyRunReadAllRows = samples.Values.SelectMany(list => list).All(s => s.Rows == LabDatabase.SeedRowCount);
        Checks.Check(
            "every measured run read exactly 10,000 rows",
            everyRunReadAllRows,
            $"runs checked: {samples.Values.Sum(list => list.Count)}");

        int trackingTracked = samples[Variants[0].Name][0].TrackedEntities;
        int noTrackingTracked = samples[Variants[1].Name][0].TrackedEntities;
        int identityTracked = samples[Variants[2].Name][0].TrackedEntities;
        Checks.Check(
            "tracking query tracks 10,000 entities; both no-tracking variants track 0",
            trackingTracked == LabDatabase.SeedRowCount && noTrackingTracked == 0 && identityTracked == 0,
            $"tracked: {trackingTracked}, {noTrackingTracked}, {identityTracked}");

        // Allocation is nearly deterministic, so it is safe to assert. Time is noisy, so it is only reported.
        double trackingBytes = Median(samples[Variants[0].Name].Select(s => (double)s.AllocatedBytes));
        double noTrackingBytes = Median(samples[Variants[1].Name].Select(s => (double)s.AllocatedBytes));
        Checks.Check(
            "AsNoTracking allocates fewer bytes than the tracking query (median)",
            noTrackingBytes < trackingBytes,
            $"tracking {trackingBytes / (1024 * 1024):F2} MB, AsNoTracking {noTrackingBytes / (1024 * 1024):F2} MB");
    }

    /// <summary>
    /// Memory still held while the DbContext and the result list are alive.
    /// The 10,000 Quote objects are the same size in every variant, so the difference between the variants
    /// is what the change tracker itself keeps (its entries and property snapshots).
    /// </summary>
    private static void MeasureRetainedMemory()
    {
        Console.WriteLine();
        Console.WriteLine($"  Memory still held while the context and the list are alive (median of {RetainedMemoryRuns} runs):");

        foreach (Variant variant in Variants)
        {
            List<double> megabytes = new();
            for (int i = 0; i < RetainedMemoryRuns; i++)
            {
                megabytes.Add(RetainedMegabytesOnce(variant));
            }

            Console.WriteLine($"    {variant.Name,-36} {Median(megabytes):F2} MB");
        }

        Console.WriteLine("    (difference between tracking and AsNoTracking = memory the change tracker itself keeps)");
    }

    /// <summary>
    /// One run in its own method on purpose. If the loop body lived in the caller, an unoptimised build could keep the
    /// previous run's list reachable while the next baseline is taken, which would hide exactly the memory we measure.
    /// NoInlining stops the compiler from merging this method back into its caller.
    /// </summary>
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static double RetainedMegabytesOnce(Variant variant)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long before = GC.GetTotalMemory(forceFullCollection: true);

        using LabDbContext context = LabDatabase.CreateContext();
        List<Quote> rows = variant.Read(context);

        long after = GC.GetTotalMemory(forceFullCollection: true);
        GC.KeepAlive(rows);
        GC.KeepAlive(context);

        return (after - before) / (1024.0 * 1024.0);
    }

    private static double Median(IEnumerable<double> values)
    {
        double[] sorted = values.OrderBy(v => v).ToArray();
        int middle = sorted.Length / 2;

        return sorted.Length % 2 == 1
            ? sorted[middle]
            : (sorted[middle - 1] + sorted[middle]) / 2.0;
    }
}
