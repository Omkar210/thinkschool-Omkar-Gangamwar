using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using Serilog.Events;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The logging rules, checked against what the real Serilog pipeline writes:
///   - correlated: every line written while handling one request carries that request's TraceId,
///     and it is the same id the client sees in an error response;
///   - structured: values are key-value properties, not text baked into the message;
///   - levels per category come from appsettings: Microsoft.AspNetCore at Warning, our code at
///     Information, EF Core's SQL only in Development.
/// </summary>
public sealed class LogCorrelationTests
{
    private const string Email = "omkar@example.com";
    private const string Password = "correct horse battery staple";

    private const string AuthServiceCategory = "QuotesApi.Auth.AuthService";
    private const string RequestLogCategory = "Serilog.AspNetCore.RequestLoggingMiddleware";
    private const string EfSqlCategory = "Microsoft.EntityFrameworkCore.Database.Command";

    // A W3C trace id: 16 bytes as 32 lowercase hex characters (what App Insights calls operation_Id).
    private static readonly Regex W3CTraceId = new("^[0-9a-f]{32}$");

    [Fact]
    public async Task EveryLogLineOfARequest_HasThatRequestsTraceId_AndTwoRequestsGetDifferentIds()
    {
        var logs = new CapturingLogSink();
        using QuotesApiFactory factory = CreateFactory(logs, "Development");
        await factory.CreateUserAsync(Email, Password);
        HttpClient client = factory.CreateClient();

        await LoginAsync(client);
        await LoginAsync(client);

        // AuthService writes one "logged in" line per successful login.
        CapturedLog[] loggedIn = logs.Entries
            .Where(e => e.Category == AuthServiceCategory && e.Message.Contains("logged in"))
            .ToArray();
        Assert.Equal(2, loggedIn.Length);
        Assert.All(loggedIn, e => Assert.Matches(W3CTraceId, e.TraceId ?? ""));
        Assert.NotEqual(loggedIn[0].TraceId, loggedIn[1].TraceId);

        // Each request's id also sits on the lines other components wrote for that same request:
        // our service, EF Core's SQL for the user lookup, and Serilog's one-line request summary.
        foreach (CapturedLog line in loggedIn)
        {
            HashSet<string> categoriesWithThisId = logs.Entries
                .Where(e => e.TraceId == line.TraceId)
                .Select(e => e.Category)
                .ToHashSet();

            Assert.Superset(
                new HashSet<string> { AuthServiceCategory, EfSqlCategory, RequestLogCategory },
                categoriesWithThisId);
        }
    }

    [Fact]
    public async Task ErrorResponseTraceId_FindsThatRequestsLogLines()
    {
        // The support workflow: a client reports the traceId from an error body, and we search the
        // logs for it. The id in the body must be the one on the log lines.
        var logs = new CapturingLogSink();
        using QuotesApiFactory factory = CreateFactory(logs, "Development");

        HttpResponseMessage response = await factory.CreateAuthenticatedClient()
            .PostAsJsonAsync("/api/collections", new { name = "ab" });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        string traceId = problem.RootElement.GetProperty("traceId").GetString()!;
        Assert.Matches(W3CTraceId, traceId);

        CapturedLog[] lines = logs.Entries.Where(e => e.TraceId == traceId).ToArray();
        Assert.Contains(lines, e => e.Message.StartsWith("Domain rule rejected"));
        CapturedLog summary = Assert.Single(lines, e => e.Category == RequestLogCategory);
        Assert.Equal(new ScalarValue(400), summary.Properties["StatusCode"]);
    }

    [Fact]
    public async Task LogValues_AreStructuredProperties_NotTextInTheMessage()
    {
        var logs = new CapturingLogSink();
        using QuotesApiFactory factory = CreateFactory(logs, "Development");
        await factory.CreateUserAsync(Email, Password);

        await LoginAsync(factory.CreateClient());

        // "User {UserId} logged in": UserId is its own typed property a log search can filter on
        // (UserId == 1), not just digits inside a sentence.
        CapturedLog loggedIn = Assert.Single(logs.Entries, e => e.Category == AuthServiceCategory && e.Message.Contains("logged in"));
        ScalarValue userId = Assert.IsType<ScalarValue>(loggedIn.Properties["UserId"]);
        Assert.IsType<int>(userId.Value);
    }

    [Fact]
    public async Task Production_LogsOurCodeAtInformation_ButNotAspNetCoreInfoOrEfSql()
    {
        var logs = new CapturingLogSink();
        using QuotesApiFactory factory = CreateFactory(logs, "Production");
        await factory.CreateUserAsync(Email, Password);

        await LoginAsync(factory.CreateClient());

        Assert.Contains(logs.Entries, e => e.Category == AuthServiceCategory && e.Level == LogLevel.Information);
        Assert.DoesNotContain(logs.Entries, e => e.Category.StartsWith("Microsoft.AspNetCore") && e.Level < LogLevel.Warning);
        Assert.DoesNotContain(logs.Entries, e => e.Category == EfSqlCategory);
    }

    [Fact]
    public async Task Development_AlsoLogsEfCoreSql()
    {
        var logs = new CapturingLogSink();
        using QuotesApiFactory factory = CreateFactory(logs, "Development");
        await factory.CreateUserAsync(Email, Password);

        await LoginAsync(factory.CreateClient());

        Assert.Contains(logs.Entries, e => e.Category == EfSqlCategory && e.Message.Contains("SELECT"));
    }

    private static QuotesApiFactory CreateFactory(CapturingLogSink logs, string environmentName) =>
        new(new SystemClock(), services => services.AddSingleton<ILogEventSink>(logs), environmentName);

    private static async Task LoginAsync(HttpClient client)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
