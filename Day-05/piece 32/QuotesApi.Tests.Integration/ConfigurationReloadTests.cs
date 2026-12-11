using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// IOptionsSnapshot&lt;T&gt; is read again for every request, so a changed setting applies to the next
/// request without restarting the app. (IOptions&lt;T&gt; would keep the value from the first read.)
/// </summary>
public sealed class ConfigurationReloadTests
{
    [Fact]
    public async Task ChangingMaxPageSizeWhileRunning_AppliesToTheNextRequest_WithoutARestart()
    {
        var settings = new ReloadableConfiguration();
        using var factory = new QuotesApiFactory(new SystemClock());
        WebApplicationFactory<Program> app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.Add(settings)));
        HttpClient client = app.CreateClient();

        HttpResponseMessage before = await client.GetAsync("/api/quotes?page=1&size=150");
        settings.Change("Quotes:MaxPageSize", "200");
        HttpResponseMessage after = await client.GetAsync("/api/quotes?page=1&size=150");

        Assert.Equal(HttpStatusCode.BadRequest, before.StatusCode);   // the default limit is 100
        Assert.Equal(HttpStatusCode.OK, after.StatusCode);            // now 200, same running app
    }

    [Fact]
    public async Task ASmallerMaxPageSize_IsAppliedAndNamedInTheError()
    {
        var settings = new ReloadableConfiguration();
        using var factory = new QuotesApiFactory(new SystemClock());
        WebApplicationFactory<Program> app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.Add(settings)));
        HttpClient client = app.CreateClient();

        settings.Change("Quotes:MaxPageSize", "5");
        HttpResponseMessage response = await client.GetAsync("/api/quotes?page=1&size=6");
        string body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Contains("between 1 and 5", body);
    }

    [Fact]
    public async Task ChangingTheAccessTokenLifetimeWhileRunning_AppliesToTheNextLogin()
    {
        const string email = "reload@example.com";
        const string password = "correct horse battery staple";
        var settings = new ReloadableConfiguration();
        using var factory = new QuotesApiFactory(new SystemClock());
        await factory.CreateUserAsync(email, password);
        WebApplicationFactory<Program> app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.Add(settings)));
        HttpClient client = app.CreateClient();

        int before = await LoginExpiresInAsync(client, email, password);
        settings.Change("Jwt:AccessTokenMinutes", "5");
        int after = await LoginExpiresInAsync(client, email, password);

        Assert.Equal(15 * 60, before);   // appsettings.json says 15 minutes
        Assert.Equal(5 * 60, after);     // IOptionsMonitor in the singleton TokenService saw the change
    }

    [Fact]
    public async Task AnInvalidValueSetWhileRunning_FailsTheRequestThatReadsIt_ThenRecoversWhenFixed()
    {
        var settings = new ReloadableConfiguration();
        using var factory = new QuotesApiFactory(new SystemClock());
        WebApplicationFactory<Program> app = factory.WithWebHostBuilder(builder =>
            builder.ConfigureAppConfiguration((_, configuration) => configuration.Add(settings)));
        HttpClient client = app.CreateClient();

        // Outside the allowed 1..1000. This in-memory source calls the change listeners on the
        // caller's own thread, so the validator's exception comes out of Change(); a real settings
        // file reloads on the file watcher's thread, where it reaches no caller (the app keeps
        // running, and the request that reads the option fails, which is what is checked below).
        Assert.ThrowsAny<Exception>(() => settings.Change("Quotes:MaxPageSize", "0"));
        HttpResponseMessage broken = await client.GetAsync("/api/quotes?page=1&size=10");
        settings.Change("Quotes:MaxPageSize", "100");
        HttpResponseMessage fixedAgain = await client.GetAsync("/api/quotes?page=1&size=10");

        Assert.Equal(HttpStatusCode.InternalServerError, broken.StatusCode);
        Assert.Equal(HttpStatusCode.OK, fixedAgain.StatusCode);
    }

    private static async Task<int> LoginExpiresInAsync(HttpClient client, string email, string password)
    {
        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/login", new { email, password });
        response.EnsureSuccessStatusCode();
        using JsonDocument body = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync());
        return body.RootElement.GetProperty("expires_in").GetInt32();
    }
}
