using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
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
///   - the DbContext uses a private in-memory SQLite database instead of the file,
///   - a random JWT signing key and fake Entra settings/metadata,
///   - the given IClock in place of SystemClock,
///   - any extra service changes a test passes in.
/// Everything else (DI, middleware, auth, policies, EF Core, migrations) is the production code.
///
/// xUnit creates a new test-class instance per test, and every test class creates its own
/// factory, so each test gets its own host and its own empty database. Nothing is shared.
/// </summary>
public sealed class QuotesApiFactory(
    IClock clock,
    Action<IServiceCollection>? configureTestServices = null,
    string environmentName = "Development") : WebApplicationFactory<Program>
{
    // A named, shared-cache in-memory database: every DbContext in this host opens its own
    // connection to the same database (safe when two requests run at once, which a single shared
    // connection is not), and no other host can see it because the name is unique.
    private readonly string _inMemoryConnectionString =
        $"Data Source=quotes-tests-{Guid.NewGuid():N};Mode=Memory;Cache=Shared";

    // An in-memory SQLite database is deleted when its last connection closes. This one stays
    // open for the life of the host so the data survives between requests; closing it in Dispose
    // throws the whole database away.
    private SqliteConnection? _keepAlive;

    /// <summary>The connection string the app is using, for tests that inspect the database.</summary>
    public string DatabaseConnectionString => _inMemoryConnectionString;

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
        var tokens = new TokenService(Services.GetRequiredService<IOptions<JwtOptions>>(), new SystemClock());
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

        // Open before the host starts: Program.cs applies the migrations at startup, into this
        // database.
        _keepAlive ??= new SqliteConnection(_inMemoryConnectionString);
        if (_keepAlive.State != System.Data.ConnectionState.Open)
            _keepAlive.Open();
        builder.UseSetting("Entra:TenantId", FakeEntra.TenantId);
        builder.UseSetting("Entra:ClientId", FakeEntra.ClientId);
        builder.UseSetting("Entra:AppIdUri", FakeEntra.AppIdUri);

        // Runs after Program.cs registered its services: swap the production clock for ours.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton(clock);

            // Override the DbContext's database. ConfigureDbContext adds to the app's own
            // AddDbContext setup (registered earlier, so this runs after it): the second
            // UseSqlite replaces the connection string, and nothing else changes. Tests can
            // still add their own options (e.g. an interceptor) the same way.
            services.ConfigureDbContext<QuotesDbContext>(options => options.UseSqlite(_inMemoryConnectionString));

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

        // Closing the last connection deletes the in-memory database; nothing is left on disk.
        SqliteConnection.ClearAllPools();
        _keepAlive?.Dispose();
    }
}
