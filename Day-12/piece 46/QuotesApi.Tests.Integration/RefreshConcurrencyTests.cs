using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The same refresh token presented twice AT THE SAME MOMENT (two browser tabs, an automatic
/// retry). Both requests read the token while it is still active. Without protection both would
/// rotate it, and one stolen token would become two valid sessions.
/// The protection: RevokedAtUtc is a concurrency token (UPDATE ... WHERE RevokedAtUtc IS NULL),
/// so the second write changes no row, EF throws DbUpdateConcurrencyException, and
/// AuthService.RefreshAsync turns that into a plain 401.
/// </summary>
public sealed class RefreshConcurrencyTests : IDisposable
{
    private const string Email = "racer@example.com";
    private const string Password = "correct horse battery staple";

    // Pause request A just before the write that rotates the token.
    private readonly PauseFirstMatchingCommandInterceptor _pauseRotation =
        new(sql => sql.Contains("UPDATE [RefreshTokens]", StringComparison.Ordinal));

    private readonly CapturingLogSink _logs = new();
    private readonly QuotesApiFactory _factory;

    public RefreshConcurrencyTests()
    {
        _factory = new QuotesApiFactory(new SystemClock(), services =>
        {
            services.AddSingleton<ILogEventSink>(_logs);
            services.ConfigureDbContext<QuotesDbContext>(options => options.AddInterceptors(_pauseRotation));
        });
    }

    [Fact]
    public async Task SameTokenRefreshedTwiceAtOnce_OnlyOneSucceeds_AndTheWinnersSessionStillWorks()
    {
        // Arrange: a logged-in user with refresh token R1.
        await _factory.CreateUserAsync(Email, Password);
        HttpClient client = _factory.CreateClient();
        string r1 = (await ReadJsonAsync(await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password })))
            .GetProperty("refresh_token").GetString()!;

        // Act: A reads R1 and is frozen right before writing; B reads R1 (still active) and wins.
        Task<HttpResponseMessage> requestA = client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r1 });
        await _pauseRotation.Reached.WaitAsync(PauseFirstMatchingCommandInterceptor.MaxWait);

        HttpResponseMessage responseB = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r1 });
        _pauseRotation.Release();
        HttpResponseMessage responseA = await requestA.WaitAsync(PauseFirstMatchingCommandInterceptor.MaxWait);

        // Assert: exactly one rotation happened.
        Assert.Equal(HttpStatusCode.OK, responseB.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, responseA.StatusCode);
        Assert.Contains(_logs.Entries, e => e.Message.Contains("was used by a concurrent request"));

        // The loser's write was rolled back: one login token + B's new one, nothing from A.
        Assert.Equal(2, await CountRefreshTokensAsync());

        // A race is not theft: B's new token keeps working (the family was NOT revoked).
        string r2 = (await ReadJsonAsync(responseB)).GetProperty("refresh_token").GetString()!;
        HttpResponseMessage nextRefresh = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r2 });
        Assert.Equal(HttpStatusCode.OK, nextRefresh.StatusCode);
    }

    private async Task<int> CountRefreshTokensAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<QuotesDbContext>().RefreshTokens.CountAsync();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.Clone();
    }

    public void Dispose() => _factory.Dispose();
}
