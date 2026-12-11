using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// SeedDevelopmentUserAsync creates one login account at startup from the DevUser:Email and
/// DevUser:Password settings, so a developer can log in locally (there is no sign-up endpoint).
/// What could go wrong, and what each test guards:
///   - it runs in Production and creates a known account there (security),
///   - it creates an account with an empty password,
///   - the app crashes on its second start because the user already exists.
/// </summary>
public sealed class DevUserSeedingTests : IDisposable
{
    private const string Email = "dev@example.com";
    private const string Password = "Dev-Passw0rd!";

    private readonly List<QuotesApiFactory> _factories = [];

    [Fact]
    public async Task Development_WithDevUserSettings_CreatesAnAccountThatCanLogIn()
    {
        WebApplicationFactory<Program> app = Start("Development", Email, Password);

        HttpResponseMessage login = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
    }

    [Fact]
    public async Task Production_WithDevUserSettings_CreatesNoAccount()
    {
        // The same settings leaking into a production environment must not create a login.
        WebApplicationFactory<Program> app = Start("Production", Email, Password);

        HttpResponseMessage login = await app.CreateClient().PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.Equal(0, await CountUsersAsync(app));
    }

    [Theory]
    [InlineData(Email, "")]        // email set, password empty: must not create a password-less account
    [InlineData("", Password)]     // password set, no email
    [InlineData("   ", Password)]  // whitespace email
    public async Task Development_WithIncompleteDevUserSettings_CreatesNoAccount(string email, string password)
    {
        WebApplicationFactory<Program> app = Start("Development", email, password);

        app.CreateClient(); // starts the host, which runs the seeding

        Assert.Equal(0, await CountUsersAsync(app));
    }

    [Fact]
    public async Task SecondStartOnTheSameDatabase_DoesNotCrashOrDuplicateTheUser()
    {
        // Every restart runs the seeding again. Without the "already exists" check, the unique
        // index on Users.Email would throw and the app would fail to start.
        WebApplicationFactory<Program> firstStart = Start("Development", Email, Password);
        firstStart.CreateClient();

        // A second host over the same database (WithWebHostBuilder reuses this factory's setup,
        // including its connection string).
        WebApplicationFactory<Program> secondStart = firstStart.WithWebHostBuilder(_ => { });
        HttpResponseMessage login = await secondStart.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Equal(1, await CountUsersAsync(secondStart));
    }

    private WebApplicationFactory<Program> Start(string environment, string email, string password)
    {
        var factory = new QuotesApiFactory(new SystemClock(), environmentName: environment);
        _factories.Add(factory);
        return factory.WithWebHostBuilder(builder => builder
            .UseSetting("DevUser:Email", email)
            .UseSetting("DevUser:Password", password));
    }

    private static async Task<int> CountUsersAsync(WebApplicationFactory<Program> app)
    {
        await using AsyncServiceScope scope = app.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().Users.CountAsync();
    }

    public void Dispose()
    {
        foreach (QuotesApiFactory factory in _factories)
            factory.Dispose();
    }
}
