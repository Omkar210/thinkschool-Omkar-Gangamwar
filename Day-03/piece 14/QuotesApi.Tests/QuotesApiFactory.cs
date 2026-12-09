using System.Net.Http.Headers;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Extensions;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests;

/// <summary>
/// Runs the real QuotesApi in memory with test-only changes: a private SQLite file, a random JWT
/// signing key, the given IClock in place of SystemClock, and any extra service changes a test
/// passes in.
/// </summary>
public sealed class QuotesApiFactory(
    IClock clock,
    Action<IServiceCollection>? configureTestServices = null,
    string environmentName = "Development") : WebApplicationFactory<Program>
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-tests-{Guid.NewGuid():N}.db");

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
        builder.UseSetting("ConnectionStrings:Quotes", $"Data Source={_databasePath}");
        builder.UseSetting("Jwt:SigningKey", SigningKeyBase64);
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

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }
}
