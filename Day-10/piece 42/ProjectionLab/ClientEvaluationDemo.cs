using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace ProjectionLab;

/// <summary>
/// Phase 3. Client-side evaluation: work that should happen in SQL Server happens in C# instead.
///
/// What EF Core really does (since EF Core 3.0):
///   - A filter it cannot translate to SQL THROWS. It does not quietly filter in memory.
///   - The final Select may call C# methods; those run on the client, on the rows already fetched.
///   - The silent, expensive accident is LEAVING the database query by accident: the source is typed
///     IEnumerable (or AsEnumerable()/ToList() is called) BEFORE the Where. From there LINQ to Objects
///     takes over, EF Core sees no filter, and every row is read.
/// This demo shows all three and proves each one from the SQL log and from the number of rows EF Core materialized.
/// </summary>
public static class ClientEvaluationDemo
{
    // The owner to look up. Each query method receives it as a method PARAMETER (like an id from an HTTP request).
    // A parameter is captured by the lambda, so EF Core sends it as a SQL parameter. A const or a static field is
    // different: EF Core pastes its value into the SQL as a literal (I saw "= 7" when I first used a static field).
    private const int OwnerId = 7;
    private const int WarmupRuns = 3;
    private const int MeasuredRuns = 10;

    public static void Run()
    {
        Checks.Section("Accidental client-side evaluation");

        int expectedRows = CountOwnerRowsInDatabase();
        Console.WriteLine();
        Console.WriteLine($"  Quotes owned by owner {OwnerId} (counted by the database): {expectedRows}");

        CaughtAndFixed(expectedRows);
        UntranslatableFilterThrows();
        ClientEvaluationInFinalSelect(expectedRows);
        MeasureCost();
    }

    // ---- 1. The accident, and the fix ---------------------------------------------------------------------------

    // THE BUG. The variable is typed IEnumerable<Quote>. DbSet<Quote> is an IEnumerable too, so this compiles
    // without a warning. But Where on an IEnumerable is Enumerable.Where (a C# delegate), not Queryable.Where
    // (an expression EF Core can translate). The filter runs in C#, after the whole table was read.
    private static List<Quote> ReadOwnerQuotesWithAccident(LabDbContext context, int ownerId)
    {
        IEnumerable<Quote> allQuotes = context.Quotes;

        return allQuotes.Where(q => q.OwnerId == ownerId).ToList();
    }

    // THE FIX. IQueryable<Quote> keeps the query as an expression, so Where becomes SQL.
    private static List<Quote> ReadOwnerQuotesFixed(LabDbContext context, int ownerId)
    {
        IQueryable<Quote> allQuotes = context.Quotes;

        return allQuotes.Where(q => q.OwnerId == ownerId).ToList();
    }

    private static void CaughtAndFixed(int expectedRows)
    {
        SqlCapture caughtSql = new();
        List<Quote> caughtResult;
        int caughtMaterialized;
        using (LabDbContext context = LabDatabase.CreateContext(caughtSql))
        {
            caughtResult = ReadOwnerQuotesWithAccident(context, OwnerId);

            // Tracking is on, so every row EF Core materialized is a tracked entity: this counts rows read.
            caughtMaterialized = context.ChangeTracker.Entries().Count();
        }

        SqlCapture fixedSql = new();
        List<Quote> fixedResult;
        int fixedMaterialized;
        using (LabDbContext context = LabDatabase.CreateContext(fixedSql))
        {
            fixedResult = ReadOwnerQuotesFixed(context, OwnerId);
            fixedMaterialized = context.ChangeTracker.Entries().Count();
        }

        Console.WriteLine();
        Console.WriteLine("  1. THE ACCIDENT: the source is typed IEnumerable<Quote>, then .Where(q => q.OwnerId == 7)");
        Console.WriteLine($"    {caughtSql.SqlOnly(0)}");
        Console.WriteLine();
        Console.WriteLine("  1. THE FIX: the source is typed IQueryable<Quote>, then .Where(q => q.OwnerId == 7)");
        Console.WriteLine($"    {fixedSql.SqlOnly(0)}");
        Console.WriteLine($"    parameters: {fixedSql.ExecutedLine(0)}");
        Console.WriteLine();

        Checks.Check(
            "accident: the SQL has no WHERE at all",
            !caughtSql.SqlOnly(0).Contains("WHERE") && caughtSql.Count == 1,
            "the database was asked for the whole table");

        Checks.Check(
            "accident: EF Core read all 10,000 rows to return a few",
            caughtMaterialized == LabDatabase.QuoteCount && caughtResult.Count == expectedRows,
            $"rows read {caughtMaterialized:N0}, rows returned {caughtResult.Count}");

        Checks.Check(
            "fix: the SQL now filters with WHERE [OwnerId] = @ownerId",
            fixedSql.SqlOnly(0).Contains("WHERE [q].[OwnerId] = @") && fixedSql.Count == 1,
            "the database does the filtering");

        Checks.Check(
            "fix: EF Core reads only the matching rows",
            fixedMaterialized == expectedRows && fixedResult.Count == expectedRows,
            $"rows read {fixedMaterialized}, rows returned {fixedResult.Count}");

        bool sameQuotes = caughtResult.Select(q => q.Id).OrderBy(id => id)
            .SequenceEqual(fixedResult.Select(q => q.Id).OrderBy(id => id));
        Checks.Check(
            "both versions return exactly the same quotes",
            sameQuotes,
            "the bug is invisible in the result; only the SQL and the row count show it");
    }

    // ---- 2. What EF Core refuses to do silently ----------------------------------------------------------------

    private static bool IsLuckyNumber(int id)
    {
        return id % 7 == 0;
    }

    private static void UntranslatableFilterThrows()
    {
        string? message = null;
        using (LabDbContext context = LabDatabase.CreateContext())
        {
            try
            {
                // EF Core cannot turn a call to my own C# method into SQL.
                context.Quotes.Where(q => IsLuckyNumber(q.Id)).ToList();
            }
            catch (InvalidOperationException exception)
            {
                message = exception.Message;
            }
        }

        // The message spans several lines. Keep the part up to "could not be translated", on one line.
        string shortMessage = "(no exception)";
        if (message != null)
        {
            const string marker = "could not be translated";
            int markerIndex = message.IndexOf(marker, StringComparison.Ordinal);
            string head = markerIndex >= 0 ? message[..(markerIndex + marker.Length)] : message;
            shortMessage = string.Join(' ', head.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        }

        Console.WriteLine();
        Console.WriteLine("  2. A Where that calls my own C# method");
        Console.WriteLine($"    InvalidOperationException: {shortMessage}");
        Console.WriteLine();

        Checks.Check(
            "an untranslatable Where throws; EF Core does not filter it in memory behind your back",
            message != null && message.Contains("could not be translated"),
            "so this kind of mistake cannot stay silent");

        // THE FIX: write the same condition inline with operators EF Core can translate (here: modulo).
        SqlCapture fixedSql = new();
        List<int> luckyIds;
        using (LabDbContext context = LabDatabase.CreateContext(fixedSql))
        {
            luckyIds = context.Quotes.Where(q => q.Id % 7 == 0).Select(q => q.Id).ToList();
        }

        // The C# method is still useful as a check: it is the answer key for the same rule.
        int expectedLuckyCount = Enumerable.Range(1, LabDatabase.QuoteCount).Count(IsLuckyNumber);

        Console.WriteLine();
        Console.WriteLine("  2. THE FIX: the same rule written inline as q.Id % 7 == 0");
        Console.WriteLine($"    {fixedSql.SqlOnly(0)}");
        Console.WriteLine();

        Checks.Check(
            "fix: the rule written with translatable operators becomes SQL",
            fixedSql.SqlOnly(0).Contains("WHERE") && fixedSql.SqlOnly(0).Contains("% 7 = 0"),
            "the database does the filtering");

        Checks.Check(
            "fix: it returns the same rows my C# method selects",
            luckyIds.Count == expectedLuckyCount && luckyIds.All(IsLuckyNumber),
            $"{luckyIds.Count} ids, expected {expectedLuckyCount}");
    }

    // ---- 3. Client evaluation EF Core does allow: the last Select ----------------------------------------------

    private static string MakeLabel(int id, string text)
    {
        return $"#{id}: {text[..20]}";
    }

    private static void ClientEvaluationInFinalSelect(int expectedRows)
    {
        int ownerId = OwnerId;
        SqlCapture sql = new();
        List<string> labels;
        using (LabDbContext context = LabDatabase.CreateContext(sql))
        {
            // MakeLabel is a C# method inside the FINAL Select. EF Core allows that: it fetches the columns the
            // method needs (Id, Text) and calls MakeLabel in C# for each row it got back.
            labels = context.Quotes
                .Where(q => q.OwnerId == ownerId)
                .Select(q => MakeLabel(q.Id, q.Text))
                .ToList();
        }

        Console.WriteLine();
        Console.WriteLine("  3. A C# method inside the final Select");
        Console.WriteLine($"    {sql.SqlOnly(0)}");
        Console.WriteLine($"    first label: {labels[0]}");
        Console.WriteLine();

        Checks.Check(
            "final Select: the C# method runs on the client, the filter still runs in SQL",
            labels.Count == expectedRows && sql.SqlOnly(0).Contains("WHERE [q].[OwnerId] = @"),
            $"{labels.Count} labels built in C#");

        Checks.Check(
            "final Select: EF Core fetched only the columns the method needs",
            sql.SqlOnly(0).Contains("[q].[Id]") && sql.SqlOnly(0).Contains("[q].[Text]")
                && !sql.SqlOnly(0).Contains("[Notes]") && !sql.SqlOnly(0).Contains("[AuthorId]"),
            "this is harmless: the rows are already filtered and narrow");

        // THE TRAP: pass the whole ENTITY to the C# method. EF Core cannot know which properties the method reads,
        // so it fetches every column of Quote, including the wide [Notes].
        SqlCapture wideSql = new();
        List<string> wideLabels;
        using (LabDbContext context = LabDatabase.CreateContext(wideSql))
        {
            wideLabels = context.Quotes
                .Where(q => q.OwnerId == ownerId)
                .Select(q => MakeLabelFromEntity(q))
                .ToList();
        }

        Console.WriteLine();
        Console.WriteLine("  3. THE TRAP: the same method taking the whole Quote entity");
        Console.WriteLine($"    {wideSql.SqlOnly(0)}");
        Console.WriteLine();

        Checks.Check(
            "trap: passing the whole entity to the C# method fetches every column, including [Notes]",
            wideSql.SqlOnly(0).Contains("[q].[Notes]") && wideSql.SqlOnly(0).Contains("[q].[AuthorId]"),
            "EF Core cannot see which properties a C# method reads, so it asks for all of them");

        Checks.Check(
            "trap: the labels are identical to the narrow version, only the SQL is wider",
            wideLabels.OrderBy(label => label).SequenceEqual(labels.OrderBy(label => label)),
            "pass the two values the method needs (id, text), not the entity");
    }

    private static string MakeLabelFromEntity(Quote quote)
    {
        return MakeLabel(quote.Id, quote.Text);
    }

    // ---- Cost of the accident ----------------------------------------------------------------------------------

    private static void MeasureCost()
    {
#if DEBUG
        Console.WriteLine("  WARNING: this is a Debug build. Run with: dotnet run -c Release -- clienteval");
#endif
        (string Name, Action<LabDbContext> Read)[] variants =
        {
            ("accident (IEnumerable, filter in C#)", context => ReadOwnerQuotesWithAccident(context, OwnerId)),
            ("fix (IQueryable, filter in SQL)", context => ReadOwnerQuotesFixed(context, OwnerId))
        };

        foreach ((string _, Action<LabDbContext> read) in variants)
        {
            for (int i = 0; i < WarmupRuns; i++)
            {
                RunOnce(read);
            }
        }

        Dictionary<string, List<(double Milliseconds, long Bytes)>> samples = variants.ToDictionary(v => v.Name, _ => new List<(double, long)>());
        for (int run = 0; run < MeasuredRuns; run++)
        {
            for (int offset = 0; offset < variants.Length; offset++)
            {
                (string name, Action<LabDbContext> read) = variants[(run + offset) % variants.Length];
                samples[name].Add(RunOnce(read));
            }
        }

        Console.WriteLine();
        Console.WriteLine($"  Cost (median of {MeasuredRuns} runs after {WarmupRuns} warm-up runs), same result either way:");
        Console.WriteLine("    {0,-40} {1,9} {2,14}", "variant", "time ms", "allocated MB");
        foreach ((string name, Action<LabDbContext> _) in variants)
        {
            Console.WriteLine("    {0,-40} {1,9:F1} {2,14:F2}",
                name,
                Median(samples[name].Select(s => s.Milliseconds)),
                Median(samples[name].Select(s => s.Bytes / (1024.0 * 1024.0))));
        }

        double accidentBytes = Median(samples[variants[0].Name].Select(s => (double)s.Bytes));
        double fixedBytes = Median(samples[variants[1].Name].Select(s => (double)s.Bytes));
        Console.WriteLine();

        Checks.Check(
            "the fix allocates fewer bytes than the accident (median)",
            fixedBytes < accidentBytes,
            $"accident {accidentBytes / (1024 * 1024):F2} MB, fix {fixedBytes / (1024 * 1024):F2} MB");
    }

    private static (double Milliseconds, long Bytes) RunOnce(Action<LabDbContext> read)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();

        long before = GC.GetTotalAllocatedBytes(precise: true);
        Stopwatch stopwatch = Stopwatch.StartNew();

        using LabDbContext context = LabDatabase.CreateContext();
        read(context);

        stopwatch.Stop();
        long after = GC.GetTotalAllocatedBytes(precise: true);

        return (stopwatch.Elapsed.TotalMilliseconds, after - before);
    }

    private static int CountOwnerRowsInDatabase()
    {
        using LabDbContext context = LabDatabase.CreateContext();
        return context.Quotes.AsNoTracking().Count(q => q.OwnerId == OwnerId);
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
