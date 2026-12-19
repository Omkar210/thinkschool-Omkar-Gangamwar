using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Contracts;
using QuotesApi.Queries;
using QuotesApi.Time;
using Xunit.Abstractions;

namespace QuotesApi.Tests.Integration;

/// <summary>A [Fact] that only runs when QUOTES_RUN_TIMING=1, so the normal test run stays fast and quiet.</summary>
public sealed class TimingFactAttribute : FactAttribute
{
    public TimingFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("QUOTES_RUN_TIMING") != "1")
            Skip = "Timing harness. Run it alone: set QUOTES_RUN_TIMING=1 and filter on CollectionQuotesTimingTests.";
    }
}

/// <summary>Timing needs a quiet machine, so this collection never runs in parallel with other tests.</summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class TimingCollection
{
    public const string Name = "Timing";
}

/// <summary>
/// EF Core against Dapper on the collection-page query, same database, same connection pool.
///
/// How the comparison is kept fair:
///   - both handlers are checked to return the same JSON before anything is timed;
///   - a fresh DI scope (a fresh DbContext) per call, as a real request has; the scope is
///     created OUTSIDE the stopwatch, so only HandleAsync is timed;
///   - 300 warm-up calls each, so EF has compiled and cached its query and Dapper has cached its
///     row reader;
///   - EF and Dapper calls are interleaved and the order alternates, so a slow moment on the
///     machine hits both versions equally;
///   - 3 rounds, to show how much the numbers move between rounds;
///   - allocation is measured in a separate pass, because asking the GC for exact numbers slows the call.
/// What it does NOT measure: HTTP, JSON writing, authentication, a remote database. The SQL Server
/// container is on the same machine, so network time is close to zero, which makes the
/// difference between the two client libraries look larger than it would be in production.
/// </summary>
[Collection(TimingCollection.Name)]
public sealed class CollectionQuotesTimingTests : IDisposable
{
    private const int WarmUpCalls = 300;
    private const int TimedCallsPerVersion = 2000;
    private const int AllocationCalls = 500;
    private const int Rounds = 3;

    private readonly ITestOutputHelper _output;
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    public CollectionQuotesTimingTests(ITestOutputHelper output)
    {
        _output = output;
    }

    private sealed record Stats(double MeanMs, double P50Ms, double P95Ms, double P99Ms, double MinMs);

    private static Stats Summarize(double[] ms)
    {
        double[] sorted = (double[])ms.Clone();
        Array.Sort(sorted);
        double At(double q) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(q * sorted.Length) - 1)];
        return new Stats(sorted.Average(), At(0.50), At(0.95), At(0.99), sorted[0]);
    }

    private async Task<CollectionQuotesResponse?> CallEfAsync(int collectionId, Stopwatch? watch)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<GetCollectionQuotesHandler>();
        var query = new GetCollectionQuotesQuery(collectionId);
        watch?.Restart();
        CollectionQuotesResponse? page = await handler.HandleAsync(query, CancellationToken.None);
        watch?.Stop();
        return page;
    }

    private async Task<CollectionQuotesResponse?> CallDapperAsync(int collectionId, Stopwatch? watch)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        var handler = scope.ServiceProvider.GetRequiredService<GetCollectionQuotesDapperHandler>();
        var query = new GetCollectionQuotesQuery(collectionId);
        watch?.Restart();
        CollectionQuotesResponse? page = await handler.HandleAsync(query, CancellationToken.None);
        watch?.Stop();
        return page;
    }

    private async Task<double> AllocatedKilobytesPerCallAsync(Func<int, Stopwatch?, Task<CollectionQuotesResponse?>> call, int collectionId)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        long total = 0;
        for (int i = 0; i < AllocationCalls; i++)
        {
            // The scope is built inside "call", so the allocation of the scope itself is
            // excluded by measuring only the delta around the whole call and subtracting nothing:
            // both versions pay the same scope cost, which cancels out in the comparison.
            long before = GC.GetTotalAllocatedBytes(precise: true);
            await call(collectionId, null);
            total += GC.GetTotalAllocatedBytes(precise: true) - before;
        }
        return total / (double)AllocationCalls / 1024.0;
    }

    [TimingFact]
    public async Task EfAgainstDapper_OnTheCollectionPageQuery()
    {
        HttpClient client = _factory.CreateAuthenticatedClient();
        var collections = new Dictionary<int, int>(); // number of quotes -> collection id
        foreach (int size in new[] { 5, 50 }) // 50 is the most a collection can hold
        {
            var quoteIds = new List<int>();
            for (int i = 1; i <= size; i++)
                quoteIds.Add(await CollectionQuotesEndpointTests.CreateQuoteAsync(client, $"Author {i}", $"A quote of some length, number {i}, so the rows carry real text."));
            collections[size] = await CollectionQuotesEndpointTests.CreateCollectionAsync(client, quoteIds.ToArray());
        }

        var report = new StringBuilder();
        report.AppendLine("# Timing: EF Core against Dapper, collection page query");
        report.AppendLine();
        report.AppendLine($"- Run at: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC");
        report.AppendLine($"- Machine: {RuntimeInformation.OSDescription}, {Environment.ProcessorCount} logical processors, {RuntimeInformation.FrameworkDescription}");
        report.AppendLine($"- Build: {(IsDebugBuild() ? "DEBUG (numbers are not meaningful)" : "Release")}");
        report.AppendLine("- Database: SQL Server 2022 in a local Docker container (Testcontainers), same machine");
        report.AppendLine($"- Per round and size: {WarmUpCalls} warm-up calls, then {TimedCallsPerVersion} timed calls of each version, interleaved; {AllocationCalls} calls for the allocation pass");
        report.AppendLine("- Timed: only `HandleAsync` (a fresh DI scope / DbContext per call, created before the stopwatch starts)");
        report.AppendLine();
        report.AppendLine("| Round | Quotes | Version | mean ms | p50 ms | p95 ms | p99 ms | min ms | KB allocated per call |");
        report.AppendLine("|---|---|---|---|---|---|---|---|---|");

        var ratios = new List<string>();

        for (int round = 1; round <= Rounds; round++)
        {
            foreach ((int size, int collectionId) in collections)
            {
                // Same answer first: a faster query that returns other data is worthless.
                string efJson = JsonSerializer.Serialize(await CallEfAsync(collectionId, null));
                string dapperJson = JsonSerializer.Serialize(await CallDapperAsync(collectionId, null));
                Assert.Equal(efJson, dapperJson);
                Assert.Equal(size, JsonSerializer.Deserialize<CollectionQuotesResponse>(dapperJson)!.Quotes.Count);

                for (int i = 0; i < WarmUpCalls; i++)
                {
                    await CallEfAsync(collectionId, null);
                    await CallDapperAsync(collectionId, null);
                }

                var efMs = new double[TimedCallsPerVersion];
                var dapperMs = new double[TimedCallsPerVersion];
                var watch = new Stopwatch();
                for (int i = 0; i < TimedCallsPerVersion; i++)
                {
                    if (i % 2 == 0)
                    {
                        await CallEfAsync(collectionId, watch);
                        efMs[i] = watch.Elapsed.TotalMilliseconds;
                        await CallDapperAsync(collectionId, watch);
                        dapperMs[i] = watch.Elapsed.TotalMilliseconds;
                    }
                    else
                    {
                        await CallDapperAsync(collectionId, watch);
                        dapperMs[i] = watch.Elapsed.TotalMilliseconds;
                        await CallEfAsync(collectionId, watch);
                        efMs[i] = watch.Elapsed.TotalMilliseconds;
                    }
                }

                double efKb = await AllocatedKilobytesPerCallAsync(CallEfAsync, collectionId);
                double dapperKb = await AllocatedKilobytesPerCallAsync(CallDapperAsync, collectionId);

                Stats ef = Summarize(efMs);
                Stats dapper = Summarize(dapperMs);
                report.AppendLine(Row(round, size, "EF Core", ef, efKb));
                report.AppendLine(Row(round, size, "Dapper", dapper, dapperKb));
                ratios.Add($"| {round} | {size} | {Fmt(ef.P50Ms / dapper.P50Ms)}x | {Fmt(ef.P99Ms / dapper.P99Ms)}x | {Fmt(efKb / dapperKb)}x |");
            }
        }

        report.AppendLine();
        report.AppendLine("EF time divided by Dapper time (above 1 means Dapper is faster):");
        report.AppendLine();
        report.AppendLine("| Round | Quotes | p50 ratio | p99 ratio | allocation ratio |");
        report.AppendLine("|---|---|---|---|---|");
        foreach (string ratio in ratios)
            report.AppendLine(ratio);

        string text = report.ToString();
        _output.WriteLine(text);

        string? outDir = Environment.GetEnvironmentVariable("QUOTES_TIMING_OUT");
        if (!string.IsNullOrWhiteSpace(outDir))
        {
            Directory.CreateDirectory(outDir);
            await File.WriteAllTextAsync(Path.Combine(outDir, "timing-results.md"), text);
        }
    }

    private static string Fmt(double value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    private static string Row(int round, int size, string version, Stats s, double kb) =>
        $"| {round} | {size} | {version} | {Fmt(s.MeanMs)} | {Fmt(s.P50Ms)} | {Fmt(s.P95Ms)} | {Fmt(s.P99Ms)} | {Fmt(s.MinMs)} | {kb.ToString("0.0", CultureInfo.InvariantCulture)} |";

    private static bool IsDebugBuild() =>
#if DEBUG
        true;
#else
        false;
#endif

    public void Dispose() => _factory.Dispose();
}
