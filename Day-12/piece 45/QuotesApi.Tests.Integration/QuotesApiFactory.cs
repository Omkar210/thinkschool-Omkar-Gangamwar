using Microsoft.Extensions.Logging.Abstractions;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.SqlClient;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Runs the real QuotesApi in memory (WebApplicationFactory: the full pipeline, no network) with
/// only these test changes:
///   - the database is a real SQL Server 2022 (Testcontainers), a fresh database per test host,
///   - a random JWT signing key and fake Entra settings/metadata,
///   - the given IClock in place of SystemClock,
///   - any extra service changes a test passes in.
/// Everything else (DI, middleware, auth, policies, EF Core with the SQL Server provider, the
/// migrations the app applies at startup) is the production code.
///
/// xUnit creates a new test-class instance per test, and every test class creates its own
/// factory, so each test gets its own host and its own empty database. Nothing is shared but the
/// SQL Server process.
/// </summary>
public sealed class QuotesApiFactory(
    IClock clock,
    Action<IServiceCollection>? configureTestServices = null,
    string environmentName = "Development") : WebApplicationFactory<Program>
{
    private string? _connectionString;

    /// <summary>
    /// The connection string the app is using: the shared container, this host's own database.
    /// The database itself is created by the app's own MigrateAsync at startup.
    /// </summary>
    public string DatabaseConnectionString =>
        _connectionString ??= SqlServerContainer.NewDatabaseConnectionStringAsync().GetAwaiter().GetResult();

    /// <summary>A fresh random 256-bit key per test host. A test can set a bad one to check startup.</summary>
    public string SigningKeyBase64 { get; init; } = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>
    /// A client that sends a valid bearer token, for tests about something other than auth.
    /// The token is minted with the real clock: the API checks expiry against real time, so a
    /// token from a test's fake clock (e.g. January 2026) would already be expired.
    /// </summary>
    public HttpClient CreateAuthenticatedClient()
    {
        HttpClient client = CreateClient();
        var tokens = new TokenService(Services.GetRequiredService<IOptionsMonitor<JwtOptions>>(), new SystemClock(), NullLogger<TokenService>.Instance);
        string token = tokens.CreateAccessToken(new User("test-user@example.com", "unused")).Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    /// <summary>Adds a user straight to the database (there is no sign-up endpoint).</summary>
    public async Task CreateUserAsync(string email, string password)
    {
        await using AsyncServiceScope scope = Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        db.Users.Add(new User(email, BCrypt.Net.BCrypt.HashPassword(password)));
        await db.SaveChangesAsync();
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development by default (it turns on scope validation). A test that depends on how the
        // app behaves in production passes "Production", which also removes the Developer
        // Exception Page.
        builder.UseEnvironment(environmentName);
        builder.UseSetting("Jwt:SigningKey", SigningKeyBase64);

        // The Testcontainers connection string, read by the app exactly like a production one
        // (AddInfrastructureServices -> UseSqlServer). WebApplicationFactory builds its host
        // synchronously, so waiting for the container here (once, on first use) is unavoidable.
        builder.UseSetting("ConnectionStrings:Quotes", DatabaseConnectionString);
        builder.UseSetting("Entra:TenantId", FakeEntra.TenantId);
        builder.UseSetting("Entra:ClientId", FakeEntra.ClientId);
        builder.UseSetting("Entra:AppIdUri", FakeEntra.AppIdUri);

        // Runs after Program.cs registered its services: swap the production clock for ours.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton(clock);

            // Give the Entra bearer handler its metadata (issuer + signing keys) directly, so it
            // never downloads it from login.microsoftonline.com. Everything else about the
            // scheme (authority, issuers, audiences, algorithm) is the production setup.
            services.Configure<JwtBearerOptions>(
                AuthServiceExtensions.EntraScheme,
                options => options.Configuration = FakeEntra.CreateMetadata());

            configureTestServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        // Drop this host's database so the shared server doesn't fill up over a run. Pooled
        // connections still point at it; clear them first. (The container itself is removed when
        // the test process exits.)
        if (_connectionString is not null)
        {
            // Only this database's pool: other tests run in parallel against their own databases.
            using (var pooled = new SqlConnection(_connectionString))
                SqlConnection.ClearPool(pooled);
            SqlServerContainer.DropDatabase(_connectionString);
        }
    }
}
