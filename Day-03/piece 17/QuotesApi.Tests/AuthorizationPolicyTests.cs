using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests;

/// <summary>
/// Authentication answers "who is calling" (401 when we can't tell).
/// Authorization answers "may they do this" (403 when we know who, and the answer is no).
///
/// Two rules are checked here:
///   - "can-edit-quotes": POST and DELETE need the quotes.write scope.
///   - "can-delete-own-quote": you may delete a quote only if you created it.
/// </summary>
public sealed class AuthorizationPolicyTests : IDisposable
{
    private const string Password = "correct horse battery staple";
    private const string OtherObjectId = "12121212-3434-5656-7878-909090909090";

    private readonly CapturingLoggerProvider _logs = new();
    private readonly QuotesApiFactory _factory;

    public AuthorizationPolicyTests()
    {
        _factory = new QuotesApiFactory(new SystemClock(), services => services.AddSingleton<ILoggerProvider>(_logs));
    }

    // ---- "can-edit-quotes": the quotes.write scope ----

    [Fact]
    public async Task NoToken_Returns401_NotForbidden()
    {
        HttpResponseMessage response = await PostQuoteAsync(bearerToken: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task LocalLoginToken_CarriesWriteScope_CanCreateQuote()
    {
        string token = await LoginAsync("writer@example.com");

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Fact]
    public async Task LocalTokenWithoutScopeClaim_Returns403()
    {
        // The shape of a token issued before this change (piece 14 tokens had no "scope").
        // The signature, issuer and audience are all valid: we know who it is (so not 401),
        // they just aren't allowed to write.
        string token = CreateLocalTokenWithoutScope();

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task EntraTokenWithOnlyAccessAsUser_Returns403()
    {
        string token = FakeEntra.CreateAccessToken(scopes: "access_as_user");

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task EntraTokenWithWriteAmongSeveralScopes_CanCreateQuote()
    {
        // Entra sends scp = "access_as_user quotes.write" as ONE claim value. A plain
        // RequireClaim("scp", "quotes.write") compares the whole string and would refuse this.
        string token = FakeEntra.CreateAccessToken(scopes: "access_as_user quotes.write");

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
    }

    [Theory]
    [InlineData("Quotes.Write")]          // scope values are case-sensitive
    [InlineData("quotes.writer")]         // no prefix matching
    [InlineData("access_as_user,quotes.write")] // the separator is a space, not a comma
    public async Task EntraTokenWithNearMissScope_Returns403(string scopes)
    {
        string token = FakeEntra.CreateAccessToken(scopes: scopes);

        HttpResponseMessage response = await PostQuoteAsync(token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- "can-delete-own-quote": only the creator may delete ----

    [Fact]
    public async Task Owner_CanDeleteOwnQuote()
    {
        string token = await LoginAsync("owner@example.com");
        int quoteId = await CreateQuoteAsync(token);

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task AnotherLocalUser_CannotDeleteTheQuote_Returns403AndLogsIt()
    {
        string owner = await LoginAsync("owner@example.com");
        string intruder = await LoginAsync("intruder@example.com");
        int quoteId = await CreateQuoteAsync(owner);

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, intruder);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await _factory.CreateClient().GetAsync($"/api/quotes/{quoteId}")).StatusCode);
        Assert.Contains(_logs.Entries, e => e.Level == LogLevel.Warning && e.EventId.Id == 4002);
    }

    [Fact]
    public async Task AnotherEntraUser_CannotDeleteTheQuote_Returns403()
    {
        int quoteId = await CreateQuoteAsync(FakeEntra.CreateAccessToken());
        string otherUser = FakeEntra.CreateAccessToken(objectId: OtherObjectId);

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, otherUser);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task SameEntraUser_WithV1Token_CanDeleteQuoteCreatedWithV2Token()
    {
        // Ownership follows the person (tenant + oid), not the token format.
        int quoteId = await CreateQuoteAsync(FakeEntra.CreateAccessToken());
        string v1Token = FakeEntra.CreateAccessToken(issuer: FakeEntra.IssuerV1, audience: FakeEntra.AppIdUri);

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, v1Token);

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
    }

    [Fact]
    public async Task EntraUser_CannotDeleteLocalUsersQuote_Returns403()
    {
        int quoteId = await CreateQuoteAsync(await LoginAsync("owner@example.com"));

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, FakeEntra.CreateAccessToken());

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Owner_WithoutWriteScope_Returns403()
    {
        // Both rules apply to DELETE: being the owner is not enough without quotes.write.
        int quoteId = await CreateQuoteAsync(FakeEntra.CreateAccessToken());
        string readOnlyToken = FakeEntra.CreateAccessToken(scopes: "access_as_user");

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, readOnlyToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task DeleteMissingQuote_Returns404()
    {
        string token = await LoginAsync("owner@example.com");

        HttpResponseMessage response = await DeleteQuoteAsync(99999, token);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task QuoteCreatedBeforeOwnersExisted_CannotBeDeletedByAnyone_Returns403()
    {
        // Rows from before this change have no owner. Nobody can prove they created them,
        // so the ownership rule refuses everyone rather than everyone being allowed.
        int legacyId = await InsertQuoteWithoutOwnerAsync();
        string token = await LoginAsync("someone@example.com");

        HttpResponseMessage response = await DeleteQuoteAsync(legacyId, token);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    // ---- Helpers ----

    private async Task<string> LoginAsync(string email)
    {
        await _factory.CreateUserAsync(email, Password);
        HttpResponseMessage response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        response.EnsureSuccessStatusCode();
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("access_token").GetString()!;
    }

    private string CreateLocalTokenWithoutScope()
    {
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = "QuotesApi",
            Audience = "QuotesApi",
            Claims = new Dictionary<string, object> { ["sub"] = "42", ["email"] = "old-token@example.com" },
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(
                new SymmetricSecurityKey(Convert.FromBase64String(_factory.SigningKeyBase64)),
                SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private async Task<HttpResponseMessage> PostQuoteAsync(string? bearerToken)
    {
        HttpClient client = ClientWith(bearerToken);
        return await client.PostAsJsonAsync("/api/quotes", new { author = "Ada Lovelace", text = "The Analytical Engine weaves algebraic patterns." });
    }

    private async Task<int> CreateQuoteAsync(string bearerToken)
    {
        HttpResponseMessage response = await PostQuoteAsync(bearerToken);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetInt32();
    }

    private Task<HttpResponseMessage> DeleteQuoteAsync(int quoteId, string bearerToken)
    {
        return ClientWith(bearerToken).DeleteAsync($"/api/quotes/{quoteId}");
    }

    private HttpClient ClientWith(string? bearerToken)
    {
        HttpClient client = _factory.CreateClient();
        if (bearerToken is not null)
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }

    private async Task<int> InsertQuoteWithoutOwnerAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO Quotes (Author, Text, IsDeleted) VALUES ('Anonymous', 'Written before owners existed.', 0)");
        return await db.Quotes.MaxAsync(q => q.Id);
    }

    public void Dispose() => _factory.Dispose();
}
