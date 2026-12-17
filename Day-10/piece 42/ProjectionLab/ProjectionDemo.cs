using System.Diagnostics;
using Microsoft.EntityFrameworkCore;

namespace ProjectionLab;

/// <summary>
/// Phase 2. The same screen ("all active quotes with the author name") written three ways:
///   A. whole entities with Include, tracking (what many first versions look like)
///   B. the same, AsNoTracking (so we separate "tracking" from "too many columns")
///   C. a projection into a DTO with Select (EF Core only asks for the columns the DTO needs)
/// The SQL of each is captured and compared; speed and allocation are measured as supporting evidence.
/// </summary>
public static class ProjectionDemo
{
    private const int WarmupRuns = 3;
    private const int MeasuredRuns = 10;

    public static void Run()
    {
        Checks.Section("Whole entities vs projection: the SQL EF Core sends");

        SqlCapture sqlA = new();
        List<QuoteListItemDto> resultA;
        using (LabDbContext context = LabDatabase.CreateContext(sqlA))
        {
            resultA = ReadWholeEntitiesTracking(context);
        }

        SqlCapture sqlB = new();
        List<QuoteListItemDto> resultB;
        using (LabDbContext context = LabDatabase.CreateContext(sqlB))
        {
            resultB = ReadWholeEntitiesNoTracking(context);
        }

        SqlCapture sqlC = new();
        List<QuoteListItemDto> resultC;
        using (LabDbContext context = LabDatabase.CreateContext(sqlC))
        {
            resultC = ReadProjection(context);
        }

        PrintSql("A. Whole entities + Include (tracking)", sqlA);
        PrintSql("B. Whole entities + Include (AsNoTracking)", sqlB);
        PrintSql("C. Projection to QuoteListItemDto", sqlC);

        CheckSql(sqlA, sqlB, sqlC);
        CheckResults(resultA, resultB, resultC);
        CheckPayload();
        CheckAuthorObjectCounts();
        MeasureCost();
    }

    /// <summary>
    /// Why can the no-tracking Include (B) allocate MORE than the tracking one (A)? Tracking does identity resolution
    /// (piece 41): 10,000 quotes share 500 authors, so one Author object per author is enough. Plain AsNoTracking has
    /// no identity resolution, so each row gets its own Author object, each with its own 600-character Biography.
    /// This check counts the distinct Author objects instead of guessing.
    /// </summary>
    private static void CheckAuthorObjectCounts()
    {
        using LabDbContext trackingContext = LabDatabase.CreateContext();
        List<Quote> tracked = trackingContext.Quotes
            .Include(q => q.Author)
            .Where(q => !q.IsDeleted)
            .ToList();

        using LabDbContext noTrackingContext = LabDatabase.CreateContext();
        List<Quote> untracked = noTrackingContext.Quotes
            .AsNoTracking()
            .Include(q => q.Author)
            .Where(q => !q.IsDeleted)
            .ToList();

        int trackedAuthorObjects = tracked.Select(q => q.Author).Distinct(ReferenceEqualityComparer.Instance).Count();
        int untrackedAuthorObjects = untracked.Select(q => q.Author).Distinct(ReferenceEqualityComparer.Instance).Count();

        Console.WriteLine();
        Checks.Check(
            "tracking shares one Author object per author; AsNoTracking creates one per row",
            trackedAuthorObjects == LabDatabase.AuthorCount && untrackedAuthorObjects == LabDatabase.QuoteCount,
            $"distinct Author objects: tracking {trackedAuthorObjects}, AsNoTracking {untrackedAuthorObjects}");
    }

    // ---- The three query variants -------------------------------------------------------------------------------

    // A: loads two whole entities per row (Quote + Author, 11 columns), tracks them, then copies four values out.
    private static List<QuoteListItemDto> ReadWholeEntitiesTracking(LabDbContext context)
    {
        List<Quote> quotes = context.Quotes
            .Include(q => q.Author)
            .Where(q => !q.IsDeleted)
            .OrderBy(q => q.Id)
            .ToList();

        return MapToDtos(quotes);
    }

    // B: same SQL as A, but EF Core does not track the entities.
    private static List<QuoteListItemDto> ReadWholeEntitiesNoTracking(LabDbContext context)
    {
        List<Quote> quotes = context.Quotes
            .AsNoTracking()
            .Include(q => q.Author)
            .Where(q => !q.IsDeleted)
            .OrderBy(q => q.Id)
            .ToList();

        return MapToDtos(quotes);
    }

    // C: the Select is part of the query, so EF Core translates it to SQL and asks only for these four columns.
    // No Include is needed: reading q.Author.Name inside the Select makes EF Core add the JOIN by itself.
    private static List<QuoteListItemDto> ReadProjection(LabDbContext context)
    {
        return context.Quotes
            .Where(q => !q.IsDeleted)
            .OrderBy(q => q.Id)
            .Select(q => new QuoteListItemDto
            {
                Id = q.Id,
                Text = q.Text,
                AuthorName = q.Author.Name,
                CreatedAtUtc = q.CreatedAtUtc
            })
            .ToList();
    }

    // In A and B this mapping runs in C# AFTER the database already sent every column.
    private static List<QuoteListItemDto> MapToDtos(List<Quote> quotes)
    {
        List<QuoteListItemDto> dtos = new(quotes.Count);
        foreach (Quote quote in quotes)
        {
            dtos.Add(new QuoteListItemDto
            {
                Id = quote.Id,
                Text = quote.Text,
                AuthorName = quote.Author.Name,
                CreatedAtUtc = quote.CreatedAtUtc
            });
        }

        return dtos;
    }

    // ---- Checks -------------------------------------------------------------------------------------------------

    private static void PrintSql(string title, SqlCapture sql)
    {
        Console.WriteLine();
        Console.WriteLine($"  {title}");
        Console.WriteLine($"    {sql.SqlOnly(0)}");
    }

    private static void CheckSql(SqlCapture sqlA, SqlCapture sqlB, SqlCapture sqlC)
    {
        Console.WriteLine();

        Checks.Check(
            "each variant sent exactly one SQL command",
            sqlA.Count == 1 && sqlB.Count == 1 && sqlC.Count == 1,
            $"commands: {sqlA.Count}, {sqlB.Count}, {sqlC.Count}");

        string textA = sqlA.SqlOnly(0);
        string textB = sqlB.SqlOnly(0);
        string textC = sqlC.SqlOnly(0);

        List<string> columnsA = SelectedColumns(textA);
        List<string> columnsC = SelectedColumns(textC);

        Checks.Check(
            "A and B send identical SQL (AsNoTracking changes nothing in the query)",
            textA == textB,
            "tracking is client-side work after the rows arrive");

        Checks.Check(
            "A selects every column of both tables, including [Notes] and [Biography]",
            columnsA.Count == 11 && textA.Contains("[q].[Notes]") && textA.Contains("[a].[Biography]"),
            $"{columnsA.Count} columns: {string.Join(", ", columnsA)}");

        Checks.Check(
            "C selects only the four columns the DTO needs",
            columnsC.Count == 4,
            $"{columnsC.Count} columns: {string.Join(", ", columnsC)}");

        Checks.Check(
            "C never touches [Notes], [Biography] or [IsDeleted] in its SELECT list",
            !string.Join(" ", columnsC).Contains("Notes")
                && !string.Join(" ", columnsC).Contains("Biography")
                && !string.Join(" ", columnsC).Contains("IsDeleted"),
            "columns the screen does not show are not fetched");

        Checks.Check(
            "C still joins Authors, although the query has no Include",
            textC.Contains("JOIN [Authors]"),
            "reading q.Author.Name inside Select is enough for EF Core to add the JOIN");

        Checks.Check(
            "the WHERE and ORDER BY are the same in A and C",
            textA.Contains("WHERE [q].[IsDeleted] = CAST(0 AS bit)") && textC.Contains("WHERE [q].[IsDeleted] = CAST(0 AS bit)")
                && textA.Contains("ORDER BY [q].[Id]") && textC.Contains("ORDER BY [q].[Id]"),
            "only the SELECT list changed");
    }

    private static void CheckResults(
        List<QuoteListItemDto> resultA,
        List<QuoteListItemDto> resultB,
        List<QuoteListItemDto> resultC)
    {
        Console.WriteLine();

        Checks.Check(
            "all three variants return all 10,000 active quotes",
            resultA.Count == LabDatabase.QuoteCount && resultB.Count == LabDatabase.QuoteCount && resultC.Count == LabDatabase.QuoteCount,
            $"rows: {resultA.Count}, {resultB.Count}, {resultC.Count}");

        bool sameValues = resultA.Count == resultC.Count;
        for (int i = 0; sameValues && i < resultA.Count; i++)
        {
            sameValues = SameItem(resultA[i], resultC[i]) && SameItem(resultB[i], resultC[i]);
        }

        Checks.Check(
            "the projection returns exactly the same values as the whole-entity versions",
            sameValues,
            "compared Id, Text, AuthorName and CreatedAtUtc row by row");
    }

    private static bool SameItem(QuoteListItemDto left, QuoteListItemDto right)
    {
        return left.Id == right.Id
            && left.Text == right.Text
            && left.AuthorName == right.AuthorName
            && left.CreatedAtUtc == right.CreatedAtUtc;
    }

    /// <summary>
    /// Estimates the data the database has to send, by adding up DATALENGTH of the selected columns for all rows.
    /// It ignores protocol overhead, so it is an estimate of the payload, not a network capture.
    /// The author's columns count once PER QUOTE ROW, because the join repeats them.
    /// </summary>
    private static void CheckPayload()
    {
        using LabDbContext context = LabDatabase.CreateContext();

        const string wholeEntitiesSql =
            "SELECT ISNULL(SUM(CAST(" +
            "DATALENGTH(q.Id) + DATALENGTH(q.AuthorId) + DATALENGTH(q.CreatedAtUtc) + DATALENGTH(q.IsDeleted) + " +
            "DATALENGTH(q.Notes) + DATALENGTH(q.OwnerId) + DATALENGTH(q.Text) + " +
            "DATALENGTH(a.Id) + DATALENGTH(a.Biography) + DATALENGTH(a.Country) + DATALENGTH(a.Name) AS bigint)), 0) AS Value " +
            "FROM Quotes q INNER JOIN Authors a ON a.Id = q.AuthorId WHERE q.IsDeleted = 0";

        const string projectionSql =
            "SELECT ISNULL(SUM(CAST(" +
            "DATALENGTH(q.Id) + DATALENGTH(q.Text) + DATALENGTH(a.Name) + DATALENGTH(q.CreatedAtUtc) AS bigint)), 0) AS Value " +
            "FROM Quotes q INNER JOIN Authors a ON a.Id = q.AuthorId WHERE q.IsDeleted = 0";

        long wholeBytes = context.Database.SqlQueryRaw<long>(wholeEntitiesSql).AsEnumerable().First();
        long projectionBytes = context.Database.SqlQueryRaw<long>(projectionSql).AsEnumerable().First();

        Console.WriteLine();
        Console.WriteLine("  Estimated payload for 10,000 rows (sum of DATALENGTH of the selected columns):");
        Console.WriteLine($"    whole entities (11 columns): {wholeBytes / (1024.0 * 1024.0):F2} MB");
        Console.WriteLine($"    projection (4 columns):      {projectionBytes / (1024.0 * 1024.0):F2} MB");
        Console.WriteLine($"    projection is {projectionBytes * 100.0 / wholeBytes:F0}% of the whole-entity payload");
        Console.WriteLine();

        Checks.Check(
            "the projection asks the database to send less than half of the data",
            projectionBytes * 2 < wholeBytes,
            $"{projectionBytes:N0} bytes against {wholeBytes:N0} bytes");
    }

    // ---- Measurement (supporting evidence; only allocation is asserted) ------------------------------------------

    private static void MeasureCost()
    {
#if DEBUG
        Console.WriteLine("  WARNING: this is a Debug build. Run with: dotnet run -c Release -- projection");
#endif
        (string Name, Action<LabDbContext> Read)[] variants =
        {
            ("A. whole entities, tracking", context => ReadWholeEntitiesTracking(context)),
            ("B. whole entities, AsNoTracking", context => ReadWholeEntitiesNoTracking(context)),
            ("C. projection to DTO", context => ReadProjection(context))
        };

        // Warm up: JIT, model building, connection pool, query plan cache.
        foreach ((string _, Action<LabDbContext> read) in variants)
        {
            for (int i = 0; i < WarmupRuns; i++)
            {
                RunOnce(read);
            }
        }

        Dictionary<string, List<(double Milliseconds, long Bytes)>> samples = variants.ToDictionary(v => v.Name, _ => new List<(double, long)>());

        // Interleave the variants, rotating the start, so a slow moment on the machine hits all of them.
        for (int run = 0; run < MeasuredRuns; run++)
        {
            for (int offset = 0; offset < variants.Length; offset++)
            {
                (string name, Action<LabDbContext> read) = variants[(run + offset) % variants.Length];
                samples[name].Add(RunOnce(read));
            }
        }

        Console.WriteLine($"  Cost of reading 10,000 rows (median of {MeasuredRuns} runs after {WarmupRuns} warm-up runs):");
        Console.WriteLine("    {0,-34} {1,9} {2,14}", "variant", "time ms", "allocated MB");
        foreach ((string name, Action<LabDbContext> _) in variants)
        {
            double medianTime = Median(samples[name].Select(s => s.Milliseconds));
            double medianMegabytes = Median(samples[name].Select(s => s.Bytes / (1024.0 * 1024.0)));
            Console.WriteLine("    {0,-34} {1,9:F1} {2,14:F2}", name, medianTime, medianMegabytes);
        }

        double bytesA = Median(samples[variants[0].Name].Select(s => (double)s.Bytes));
        double bytesB = Median(samples[variants[1].Name].Select(s => (double)s.Bytes));
        double bytesC = Median(samples[variants[2].Name].Select(s => (double)s.Bytes));
        Console.WriteLine();

        Checks.Check(
            "the projection allocates fewer bytes than both whole-entity versions (median)",
            bytesC < bytesA && bytesC < bytesB,
            $"A {bytesA / (1024 * 1024):F2} MB, B {bytesB / (1024 * 1024):F2} MB, C {bytesC / (1024 * 1024):F2} MB");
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

    // ---- Helpers ------------------------------------------------------------------------------------------------

    /// <summary>The column list of a SELECT, e.g. "[q].[Id], [q].[Text]" gives two entries.</summary>
    private static List<string> SelectedColumns(string sql)
    {
        const string selectKeyword = "SELECT ";
        const string fromKeyword = " FROM ";

        int start = sql.IndexOf(selectKeyword, StringComparison.Ordinal) + selectKeyword.Length;
        int end = sql.IndexOf(fromKeyword, StringComparison.Ordinal);

        return sql[start..end].Split(", ").ToList();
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
