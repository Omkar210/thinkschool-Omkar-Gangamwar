using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

public sealed class AuthTests : IDisposable
{
    private const string Email = "omkar@example.com";
    private const string Password = "correct horse battery staple";

    private readonly QuotesApiFactory _factory = new(new SystemClock());

    // ---- POST /api/auth/login ----

    [Fact]
    public async Task Login_ValidCredentials_ReturnsTokensAndStoresOnlyTheRefreshTokenHash()
    {
        HttpClient client = _factory.CreateClient();
        await CreateUserAsync(Email, Password);

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        JsonElement body = await ReadJsonAsync(response);
        Assert.Equal(3, body.GetProperty("access_token").GetString()!.Split('.').Length); // header.payload.signature
        Assert.Equal(900, body.GetProperty("expires_in").GetInt32());

        string refreshToken = body.GetProperty("refresh_token").GetString()!;
        RefreshToken stored = await SingleRefreshTokenAsync();
        Assert.Equal(TokenService.HashRefreshToken(refreshToken), stored.TokenHash);
        Assert.NotEqual(refreshToken, stored.TokenHash);
    }

    [Fact]
    public async Task Login_EmailInDifferentCase_Succeeds()
    {
        HttpClient client = _factory.CreateClient();
        await CreateUserAsync(Email, Password);

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/login", new { email = "  OMKAR@Example.COM ", password = Password });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Login_WrongPasswordOrUnknownEmail_SameGeneric401()
    {
        HttpClient client = _factory.CreateClient();
        await CreateUserAsync(Email, Password);

        HttpResponseMessage wrongPassword = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = "wrong" });
        HttpResponseMessage unknownEmail = await client.PostAsJsonAsync("/api/auth/login", new { email = "nobody@example.com", password = Password });

        Assert.Equal(HttpStatusCode.Unauthorized, wrongPassword.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, unknownEmail.StatusCode);
        string? wrongPasswordTitle = Title(await wrongPassword.Content.ReadAsStringAsync());
        string? unknownEmailTitle = Title(await unknownEmail.Content.ReadAsStringAsync());
        Assert.Equal("Invalid email or password.", wrongPasswordTitle);
        Assert.Equal(wrongPasswordTitle, unknownEmailTitle);
    }

    [Fact]
    public async Task Login_MissingFields_Returns400()
    {
        HttpClient client = _factory.CreateClient();

        HttpResponseMessage response = await client.PostAsJsonAsync("/api/auth/login", new { });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    // ---- POST/DELETE /api/quotes are locked down; GET stays open ----

    [Fact]
    public async Task PostQuote_WithoutToken_Returns401WithBearerChallenge()
    {
        HttpClient client = _factory.CreateClient();

        HttpResponseMessage response = await PostQuoteAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Equal("Bearer", response.Headers.WwwAuthenticate.Single().ToString());
    }

    [Fact]
    public async Task PostQuote_WithTokenFromLogin_Returns201()
    {
        HttpClient client = _factory.CreateClient();
        await CreateUserAsync(Email, Password);
        HttpResponseMessage login = await client.PostAsJsonAsync("/api/auth/login", new { email = Email, password = Password });
        string accessToken = (await ReadJsonAsync(login)).GetProperty("access_token").GetString()!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", accessToken);

        HttpResponseMessage response = await PostQuoteAsync(client);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task PostQuote_WithExpiredToken_Returns401WithInvalidTokenError()
    {
        HttpClient client = _factory.CreateClient();
        // Same key, issuer and audience as a real token; only the times are an hour in the past,
        // so it expired 45 minutes ago (well past the 30-second clock skew).
        var pastClock = new FakeClock(DateTimeOffset.UtcNow.AddHours(-1));
        var tokens = new TokenService(_factory.Services.GetRequiredService<IOptionsMonitor<JwtOptions>>(), pastClock, NullLogger<TokenService>.Instance);
        string expiredToken = tokens.CreateAccessToken(new User(Email, "unused")).Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", expiredToken);

        HttpResponseMessage response = await PostQuoteAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        string challenge = response.Headers.WwwAuthenticate.Single().ToString();
        Assert.StartsWith("Bearer error=\"invalid_token\"", challenge);
        Assert.Contains("The token expired at", challenge);
    }

    [Fact]
    public async Task PostQuote_WithTokenSignedByAnotherKey_Returns401()
    {
        HttpClient client = _factory.CreateClient();
        JwtOptions real = _factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var otherKey = new JwtOptions
        {
            Issuer = real.Issuer,
            Audience = real.Audience,
            SigningKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)),
            AccessTokenMinutes = 15
        };
        string forgedToken = new TokenService(new TestOptionsMonitor<JwtOptions>(otherKey), new SystemClock(), NullLogger<TokenService>.Instance)
            .CreateAccessToken(new User(Email, "unused")).Token;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", forgedToken);

        HttpResponseMessage response = await PostQuoteAsync(client);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task DeleteQuote_WithoutToken_Returns401_ButGetStaysOpen()
    {
        HttpClient client = _factory.CreateClient();

        HttpResponseMessage delete = await client.DeleteAsync("/api/quotes/1");
        HttpResponseMessage get = await client.GetAsync("/api/quotes");

        Assert.Equal(HttpStatusCode.Unauthorized, delete.StatusCode);
        Assert.Equal(HttpStatusCode.OK, get.StatusCode);
    }

    // ---- Configuration ----

    [Fact]
    public void Startup_WithKeyShorterThan256Bits_Fails()
    {
        using var factory = new QuotesApiFactory(new SystemClock())
        {
            SigningKeyBase64 = Convert.ToBase64String(RandomNumberGenerator.GetBytes(16))
        };

        var error = Assert.ThrowsAny<Exception>(() => factory.CreateClient());

        Assert.Contains("Jwt:SigningKey must be base64 of at least 32 random bytes", error.ToString());
    }

    // ---- Helpers ----

    private async Task CreateUserAsync(string email, string password)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        db.Users.Add(new User(email, BCrypt.Net.BCrypt.HashPassword(password)));
        await db.SaveChangesAsync();
    }

    private async Task<RefreshToken> SingleRefreshTokenAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        return await db.RefreshTokens.SingleAsync();
    }

    private static Task<HttpResponseMessage> PostQuoteAsync(HttpClient client)
    {
        return client.PostAsJsonAsync("/api/quotes", new { author = "Seneca", text = "Luck is what happens when preparation meets opportunity." });
    }

    private static string? Title(string problemJson)
    {
        return JsonDocument.Parse(problemJson).RootElement.GetProperty("title").GetString();
    }

    private static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response)
    {
        using JsonDocument document = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return document.RootElement.Clone();
    }

    public void Dispose() => _factory.Dispose();
}
