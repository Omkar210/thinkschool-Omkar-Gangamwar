using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Data;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Ownership cases that only an integration test can show, because they need real tokens from
/// both issuers, real rows, or rows from before owners were recorded.
///
/// Piece 18 removed 12 cases from this class that other tests now cover (caution 2: no wiring
/// is left without a test). Where each one went:
///   NoToken_Returns401_NotForbidden                 -> SecurityMatrixTests.Anonymous_Gets401
///   LocalLoginToken_CarriesWriteScope_CanCreateQuote -> SecurityMatrixTests.OwnerWithWriteScope_Succeeds(local)
///                                                       + TokenServiceTests (scope claim)
///   LocalTokenWithoutScopeClaim_Returns403           -> SecurityMatrixTests.OwnerWithoutWriteScope_Gets403AndChangesNothing
///   EntraTokenWithOnlyAccessAsUser_Returns403        -> same (rule) + QuotePoliciesTests (scp "access_as_user")
///   EntraTokenWithWriteAmongSeveralScopes_...        -> SecurityMatrixTests.OwnerWithWriteScope_Succeeds(entra),
///                                                       whose token has scp "access_as_user quotes.write"
///   EntraTokenWithNearMissScope_Returns403 (x3)      -> QuotePoliciesTests.HasScope_GivenOneClaim_...
///   Owner_CanDeleteOwnQuote                          -> SecurityMatrixTests.OwnerWithWriteScope_Succeeds(DELETE quote)
///   AnotherLocalUser_CannotDeleteTheQuote_..._LogsIt -> SecurityMatrixTests.SomeoneElse_..._ChangesNothing(local)
///                                                       + ResourceOwnerAuthorizationHandlerTests (Warning 4002)
///   AnotherEntraUser_CannotDeleteTheQuote_Returns403 -> SecurityMatrixTests.SomeoneElse_..._ChangesNothing(entra)
///   Owner_WithoutWriteScope_Returns403               -> SecurityMatrixTests.OwnerWithoutWriteScope_..._(DELETE quote)
/// </summary>
public sealed class AuthorizationPolicyTests : IDisposable
{
    private const string Password = "correct horse battery staple";

    private readonly QuotesApiFactory _factory = new(new SystemClock());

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
        // The two issuers' users never share an owner id, even through the real token handlers.
        int quoteId = await CreateQuoteAsync(await LoginAsync("owner@example.com"));

        HttpResponseMessage response = await DeleteQuoteAsync(quoteId, FakeEntra.CreateAccessToken());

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
        // Rows from before migration AddQuoteOwner have OwnerId NULL. Nobody can prove they
        // created them, so the ownership rule refuses everyone rather than allowing everyone.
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

    private async Task<int> CreateQuoteAsync(string bearerToken)
    {
        HttpResponseMessage response = await ClientWith(bearerToken)
            .PostAsJsonAsync("/api/quotes", new { author = "Ada Lovelace", text = "The Analytical Engine weaves algebraic patterns." });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetInt32();
    }

    private Task<HttpResponseMessage> DeleteQuoteAsync(int quoteId, string bearerToken)
    {
        return ClientWith(bearerToken).DeleteAsync($"/api/quotes/{quoteId}");
    }

    private HttpClient ClientWith(string bearerToken)
    {
        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return client;
    }

    private async Task<int> InsertQuoteWithoutOwnerAsync()
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        await db.Database.ExecuteSqlRawAsync(
            "INSERT INTO [Quotes] ([Author], [Text], [IsDeleted]) VALUES (N'Anonymous', N'Written before owners existed.', 0)");
        return await db.Quotes.MaxAsync(q => q.Id);
    }

    public void Dispose() => _factory.Dispose();
}
