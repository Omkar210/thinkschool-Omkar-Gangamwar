using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog.Core;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// POST /api/auth/refresh and /api/auth/logout: rotation, single use, expiry, logout, and reuse
/// detection that revokes the whole family.
/// </summary>
public sealed class RefreshTokenTests : IDisposable
{
    private const string Email = "omkar@example.com";
    private const string Password = "correct horse battery staple";

    // Starts at the real time, so access tokens it mints are valid; tests move it forward to
    // expire refresh tokens without waiting 7 days.
    private readonly FakeClock _clock = new(DateTimeOffset.UtcNow);
    private readonly CapturingLogSink _logs = new();
    private readonly QuotesApiFactory _factory;
    private readonly HttpClient _client;
    private bool _userCreated;

    public RefreshTokenTests()
    {
        _factory = new QuotesApiFactory(_clock, services => services.AddSingleton<ILogEventSink>(_logs));
        _client = _factory.CreateClient();
    }

    [Fact]
    public async Task Refresh_ValidToken_ReturnsNewPairAndUsesUpTheOldOne()
    {
        TokenPair first = await LoginAsync();

        HttpResponseMessage response = await RefreshAsync(first.RefreshToken);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        TokenPair second = await ReadPairAsync(response);
        Assert.NotEqual(first.RefreshToken, second.RefreshToken);
        Assert.Equal(HttpStatusCode.Created, (await PostQuoteAsync(second.AccessToken)).StatusCode);

        RefreshToken oldRow = await FindAsync(first.RefreshToken);
        RefreshToken newRow = await FindAsync(second.RefreshToken);
        Assert.NotNull(oldRow.RevokedAtUtc);
        Assert.Equal(newRow.TokenHash, oldRow.ReplacedByTokenHash);
        Assert.Equal(oldRow.FamilyId, newRow.FamilyId);
        Assert.Null(newRow.RevokedAtUtc);
    }

    [Fact]
    public async Task Refresh_ReplacedTokenPresentedAgain_RevokesTheWholeFamilyAndLogsSecurityEvent()
    {
        // Arrange: login -> R1, then two normal refreshes: R1 -> R2 -> R3. R3 is the live token.
        TokenPair r1 = await LoginAsync();
        TokenPair r2 = await ReadPairAsync(await RefreshAsync(r1.RefreshToken));
        TokenPair r3 = await ReadPairAsync(await RefreshAsync(r2.RefreshToken));

        // Act: an attacker (or a stale client) presents R1, which was replaced long ago.
        HttpResponseMessage reuse = await RefreshAsync(r1.RefreshToken);

        // Assert: the reuse is refused...
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);

        // ...and the live token R3 is dead too, so whoever holds it must log in again.
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(r3.RefreshToken)).StatusCode);

        // ...every token in the family is revoked...
        Guid familyId = (await FindAsync(r1.RefreshToken)).FamilyId;
        List<RefreshToken> family = await FamilyAsync(familyId);
        Assert.Equal(3, family.Count);
        Assert.All(family, token => Assert.NotNull(token.RevokedAtUtc));

        // ...and exactly one security event was logged, as a warning with its own event id.
        CapturedLog securityEvent = Assert.Single(_logs.Entries, e => e.EventId == AuthService.RefreshTokenReuseDetected);
        Assert.Equal(LogLevel.Warning, securityEvent.Level);
        Assert.Contains("SECURITY", securityEvent.Message);
    }

    [Fact]
    public async Task Refresh_ReuseInOneLogin_DoesNotAffectAnotherLogin()
    {
        TokenPair laptop = await LoginAsync();
        TokenPair phone = await LoginAsync();
        await RefreshAsync(laptop.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(laptop.RefreshToken)).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await RefreshAsync(phone.RefreshToken)).StatusCode);
    }

    [Fact]
    public async Task Refresh_ExpiredToken_Returns401WithoutSecurityEvent()
    {
        TokenPair pair = await LoginAsync();
        _clock.Advance(TimeSpan.FromDays(7) + TimeSpan.FromSeconds(1));

        HttpResponseMessage response = await RefreshAsync(pair.RefreshToken);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain(_logs.Entries, e => e.EventId == AuthService.RefreshTokenReuseDetected);
    }

    [Fact]
    public async Task Refresh_UnknownToken_Returns401_MissingToken_Returns400()
    {
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync("not-a-real-token")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostAsJsonAsync("/api/auth/refresh", new { })).StatusCode);
    }

    [Theory]
    [InlineData("{}")]                        // no refresh_token at all
    [InlineData("{\"refresh_token\":\"  \"}")] // blank
    public async Task Logout_WithoutRefreshToken_Returns400ProblemDetailsNaming_refresh_token(string body)
    {
        // Logout answers 204 for an unknown token on purpose (it never reveals whether a token
        // existed), but a request with no token at all is a client bug and gets a 400.
        using var content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");

        HttpResponseMessage response = await _client.PostAsync("/api/auth/logout", content);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        using JsonDocument problem = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        Assert.Equal("Refresh token is required.", problem.RootElement.GetProperty("errors").GetProperty("refresh_token")[0].GetString());
    }

    [Fact]
    public async Task Logout_RevokesTheToken_AndRefreshThenFailsWithoutSecurityEvent()
    {
        TokenPair pair = await LoginAsync();

        HttpResponseMessage logout = await _client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = pair.RefreshToken });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await RefreshAsync(pair.RefreshToken)).StatusCode);
        RefreshToken row = await FindAsync(pair.RefreshToken);
        Assert.NotNull(row.RevokedAtUtc);
        Assert.Null(row.ReplacedByTokenHash);
        Assert.DoesNotContain(_logs.Entries, e => e.EventId == AuthService.RefreshTokenReuseDetected);
    }

    [Fact]
    public async Task Logout_UnknownToken_Returns204()
    {
        HttpResponseMessage logout = await _client.PostAsJsonAsync("/api/auth/logout", new { refresh_token = "not-a-real-token" });

        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
    }

    [Fact]
    public async Task RevokingTheSameTokenFromTwoContexts_SecondSaveFails()
    {
        // The guard behind "two simultaneous refreshes with one token": RevokedAtUtc is a
        // concurrency token, so the second writer's UPDATE matches no row and EF throws.
        TokenPair pair = await LoginAsync();
        string hash = TokenService.HashRefreshToken(pair.RefreshToken);
        await using AsyncServiceScope first = _factory.Services.CreateAsyncScope();
        await using AsyncServiceScope second = _factory.Services.CreateAsyncScope();
        QuotesDbContext firstDb = first.ServiceProvider.GetRequiredService<QuotesDbContext>();
        QuotesDbContext secondDb = second.ServiceProvider.GetRequiredService<QuotesDbContext>();
        RefreshToken firstCopy = await firstDb.RefreshTokens.SingleAsync(t => t.TokenHash == hash);
        RefreshToken secondCopy = await secondDb.RefreshTokens.SingleAsync(t => t.TokenHash == hash);

        firstCopy.Revoke(DateTime.UtcNow, "first-child");
        await firstDb.SaveChangesAsync();
        secondCopy.Revoke(DateTime.UtcNow, "second-child");

        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(() => secondDb.SaveChangesAsync());
    }

    // ---- Helpers ----

    private sealed record TokenPair(string AccessToken, string RefreshToken);

    private async Task<TokenPair> LoginAsync()
    {
        if (!_userCreated)
        {
            await _factory.CreateUserAsync(Email, Password);
            _userCreated = true;
        }

        HttpResponseMessage response = await _client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await ReadPairAsync(response);
    }

    private Task<HttpResponseMessage> RefreshAsync(string refreshToken)
    {
        return _client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = refreshToken });
    }

    private async Task<HttpResponseMessage> PostQuoteAsync(string accessToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/quotes")
        {
            Content = JsonContent.Create(new { author = "Seneca", text = "Luck is what happens when preparation meets opportunity." })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);
        return await _client.SendAsync(request);
    }

    private static async Task<TokenPair> ReadPairAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return new TokenPair(
            json.RootElement.GetProperty("access_token").GetString()!,
            json.RootElement.GetProperty("refresh_token").GetString()!);
    }

    private async Task<RefreshToken> FindAsync(string refreshToken)
    {
        string hash = TokenService.HashRefreshToken(refreshToken);
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.RefreshTokens.AsNoTracking().SingleAsync(t => t.TokenHash == hash);
    }

    private async Task<List<RefreshToken>> FamilyAsync(Guid familyId)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.RefreshTokens.AsNoTracking().Where(t => t.FamilyId == familyId).ToListAsync();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
    }
}
