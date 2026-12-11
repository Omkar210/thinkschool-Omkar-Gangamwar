using Microsoft.Extensions.Logging.Abstractions;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Auth;
using QuotesApi.Data;
using QuotesApi.Models;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The whole API's security in one place: every mutating endpoint, called with tokens from
/// both issuers (our own login and Entra ID), by
///   - nobody (no token)                     -> 401
///   - the owner, but without quotes.write   -> 403
///   - someone else, with quotes.write       -> 403 (endpoints with an ownership rule)
///   - the owner, with quotes.write          -> success
/// plus expired tokens (401) and a revoked refresh-token chain (401).
/// </summary>
public sealed class SecurityMatrixTests : IDisposable
{
    private const string Password = "correct horse battery staple";
    private const string OwnerEmail = "alice@example.com";
    private const string OtherEmail = "bob@example.com";
    private const string OtherObjectId = "12121212-3434-5656-7878-909090909090";

    private readonly QuotesApiFactory _factory = new(new SystemClock());

    // ---- The endpoints under test ----

    /// <summary>Every POST/PUT/PATCH/DELETE the API has, except the token endpoints in /api/auth.</summary>
    public static readonly string[] MutatingEndpoints =
    [
        "POST /api/quotes",
        "DELETE /api/quotes/{id}",
        "POST /api/collections",
        "POST /api/collections/{id}/items",
        "DELETE /api/collections/{id}/items/{quoteId}"
    ];

    /// <summary>The ones where "is it yours?" also applies.</summary>
    public static readonly string[] OwnedResourceEndpoints =
    [
        "DELETE /api/quotes/{id}",
        "POST /api/collections/{id}/items",
        "DELETE /api/collections/{id}/items/{quoteId}"
    ];

    /// <summary>/api/auth is anonymous on purpose: it is where tokens come from.</summary>
    private static readonly string[] AnonymousByDesign =
    [
        "POST /api/auth/login",
        "POST /api/auth/refresh",
        "POST /api/auth/logout"
    ];

    public static TheoryData<string, string> EveryEndpointForBothIssuers()
    {
        var data = new TheoryData<string, string>();
        foreach (string endpoint in MutatingEndpoints)
        {
            data.Add(endpoint, "local");
            data.Add(endpoint, "entra");
        }
        return data;
    }

    public static TheoryData<string, string> OwnedEndpointsForBothIssuers()
    {
        var data = new TheoryData<string, string>();
        foreach (string endpoint in OwnedResourceEndpoints)
        {
            data.Add(endpoint, "local");
            data.Add(endpoint, "entra");
        }
        return data;
    }

    public static TheoryData<string> EveryEndpoint() => new(MutatingEndpoints);

    // ---- 401: anonymous ----

    [Theory]
    [MemberData(nameof(EveryEndpoint))]
    public async Task Anonymous_Gets401(string endpoint)
    {
        string ownerToken = FakeEntra.CreateAccessToken(); // only used to set up data
        HttpRequestMessage request = await PrepareRequestAsync(endpoint, ownerToken);

        HttpResponseMessage response = await SendAsync(request, bearerToken: null);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- 403: authenticated, wrong policy ----

    /// <summary>
    /// Run with our own tokens only: whether "scope"/"scp" grants quotes.write is the same rule
    /// for both issuers and is unit-tested in QuotePoliciesTests. What this proves is the wiring:
    /// every endpoint has the scope policy attached, and a refusal changes nothing.
    /// (Entra's "scp" reaching the policy unmapped is proven by OwnerWithWriteScope_Succeeds.)
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryEndpoint))]
    public async Task OwnerWithoutWriteScope_Gets403AndChangesNothing(string endpoint)
    {
        Callers callers = await CallersForAsync("local");
        HttpRequestMessage request = await PrepareRequestAsync(endpoint, callers.Owner);
        string before = await SnapshotAsync(endpoint, request);

        HttpResponseMessage response = await SendAsync(request, callers.OwnerWithoutScope);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, await SnapshotAsync(endpoint, request));
    }

    [Theory]
    [MemberData(nameof(OwnedEndpointsForBothIssuers))]
    public async Task SomeoneElse_WithWriteScope_Gets403AndChangesNothing(string endpoint, string issuer)
    {
        Callers callers = await CallersForAsync(issuer);
        HttpRequestMessage request = await PrepareRequestAsync(endpoint, callers.Owner);
        string before = await SnapshotAsync(endpoint, request);

        HttpResponseMessage response = await SendAsync(request, callers.SomeoneElse);

        // A 403 that still deleted or changed the data would be worse than no check at all.
        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal(before, await SnapshotAsync(endpoint, request));
    }

    // ---- 2xx: authenticated, right policy ----

    [Theory]
    [MemberData(nameof(EveryEndpointForBothIssuers))]
    public async Task OwnerWithWriteScope_Succeeds(string endpoint, string issuer)
    {
        Callers callers = await CallersForAsync(issuer);
        HttpRequestMessage request = await PrepareRequestAsync(endpoint, callers.Owner);

        HttpResponseMessage response = await SendAsync(request, callers.Owner);

        Assert.Equal(ExpectedSuccess(endpoint), response.StatusCode);
    }

    // ---- 401: expired tokens ----

    [Fact]
    public async Task ExpiredOwnToken_Gets401()
    {
        // Minted by the real TokenService, but "an hour ago": its 15-minute lifetime is over.
        var anHourAgo = new FakeClock(DateTimeOffset.UtcNow.AddHours(-1));
        var tokens = new TokenService(_factory.Services.GetRequiredService<IOptionsMonitor<JwtOptions>>(), anHourAgo, NullLogger<TokenService>.Instance);
        string expired = tokens.CreateAccessToken(new User(OwnerEmail, "unused")).Token;

        HttpResponseMessage response = await SendAsync(await PrepareRequestAsync("POST /api/quotes", expired), expired);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task ExpiredEntraToken_Gets401()
    {
        string expired = FakeEntra.CreateAccessToken(expiresUtc: DateTime.UtcNow.AddMinutes(-5));

        HttpResponseMessage response = await SendAsync(await PrepareRequestAsync("POST /api/quotes", expired), expired);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    // ---- 401: revoked refresh chain ----

    [Fact]
    public async Task ReusedRefreshToken_RevokesTheWholeChain_LatestTokenThenGets401()
    {
        await _factory.CreateUserAsync(OwnerEmail, Password);
        HttpClient client = _factory.CreateClient();
        (string _, string r1) = await ReadTokensAsync(await client.PostAsJsonAsync("/api/auth/login", new { email = OwnerEmail, password = Password }));
        (string _, string r2) = await ReadTokensAsync(await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r1 }));

        // An attacker replays the stolen, already-used r1: reuse detected, chain revoked.
        HttpResponseMessage replay = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r1 });
        // The legitimate user's latest token now fails too.
        HttpResponseMessage latest = await client.PostAsJsonAsync("/api/auth/refresh", new { refresh_token = r2 });

        Assert.Equal(HttpStatusCode.Unauthorized, replay.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, latest.StatusCode);
    }

    // ---- The guard: no mutating endpoint without a policy ----

    [Fact]
    public void EveryMutatingEndpoint_RequiresANamedPolicy_ExceptTheTokenEndpoints()
    {
        // Reads the endpoints the running app really registered, so a new endpoint someone adds
        // later without a policy fails this test instead of shipping open.
        EndpointDataSource endpoints = _factory.Services.GetRequiredService<EndpointDataSource>();
        var found = new List<string>();
        var problems = new List<string>();

        foreach (RouteEndpoint endpoint in endpoints.Endpoints.OfType<RouteEndpoint>())
        {
            IReadOnlyList<string> methods = endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? [];
            foreach (string method in methods.Where(m => m is not ("GET" or "HEAD" or "OPTIONS")))
            {
                // "/api/collections" + "/" in a route group comes out as "/api/collections/".
                string route = endpoint.RoutePattern.RawText!.Trim('/').Replace(":int}", "}");
                string name = $"{method} /{route}";
                found.Add(name);

                bool anonymous = endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null;
                string[] policies = endpoint.Metadata.GetOrderedMetadata<IAuthorizeData>()
                    .Select(a => a.Policy)
                    .OfType<string>()
                    .ToArray();

                if (AnonymousByDesign.Contains(name))
                {
                    if (!anonymous)
                        problems.Add($"{name} should be explicitly anonymous");
                }
                else if (anonymous || policies.Length == 0)
                {
                    problems.Add($"{name} has no named authorization policy");
                }
            }
        }

        Assert.Empty(problems);
        // And the matrix above covers exactly the endpoints that exist.
        Assert.Equal(MutatingEndpoints.Concat(AnonymousByDesign).Order(), found.Order());
    }

    // ---- Helpers ----

    private sealed record Callers(string Owner, string OwnerWithoutScope, string SomeoneElse);

    private async Task<Callers> CallersForAsync(string issuer)
    {
        if (issuer == "entra")
        {
            return new Callers(
                Owner: FakeEntra.CreateAccessToken(),
                OwnerWithoutScope: FakeEntra.CreateAccessToken(scopes: "access_as_user"), // same oid, no write scope
                SomeoneElse: FakeEntra.CreateAccessToken(objectId: OtherObjectId));
        }

        string owner = await LoginAsync(OwnerEmail);
        string someoneElse = await LoginAsync(OtherEmail);
        string ownerWithoutScope = await CreateLocalTokenWithoutScopeAsync(OwnerEmail);
        return new Callers(owner, ownerWithoutScope, someoneElse);
    }

    /// <summary>
    /// Creates whatever the endpoint needs (as <paramref name="ownerToken"/>) and returns the
    /// request to send. The caller decides which token goes on it.
    /// </summary>
    private async Task<HttpRequestMessage> PrepareRequestAsync(string endpoint, string ownerToken)
    {
        switch (endpoint)
        {
            case "POST /api/quotes":
                return Json(HttpMethod.Post, "/api/quotes", new { author = "Ada Lovelace", text = "The engine weaves patterns." });

            case "DELETE /api/quotes/{id}":
            {
                int quoteId = await CreateQuoteAsync(ownerToken);
                return new HttpRequestMessage(HttpMethod.Delete, $"/api/quotes/{quoteId}");
            }

            case "POST /api/collections":
                return Json(HttpMethod.Post, "/api/collections", new { name = "Favourites" });

            case "POST /api/collections/{id}/items":
            {
                int quoteId = await CreateQuoteAsync(ownerToken);
                int collectionId = await CreateCollectionAsync(ownerToken);
                return Json(HttpMethod.Post, $"/api/collections/{collectionId}/items", new { quoteId });
            }

            case "DELETE /api/collections/{id}/items/{quoteId}":
            {
                int quoteId = await CreateQuoteAsync(ownerToken);
                int collectionId = await CreateCollectionAsync(ownerToken);
                HttpResponseMessage added = await SendAsync(
                    Json(HttpMethod.Post, $"/api/collections/{collectionId}/items", new { quoteId }), ownerToken);
                Assert.Equal(HttpStatusCode.OK, added.StatusCode);
                return new HttpRequestMessage(HttpMethod.Delete, $"/api/collections/{collectionId}/items/{quoteId}");
            }

            default:
                throw new ArgumentException($"No setup for {endpoint}", nameof(endpoint));
        }
    }

    /// <summary>
    /// What the endpoint would change, read back so a test can check it is unchanged:
    /// for creates, how many rows exist; otherwise the resource itself, as the API returns it.
    /// </summary>
    private async Task<string> SnapshotAsync(string endpoint, HttpRequestMessage request)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        switch (endpoint)
        {
            case "POST /api/quotes":
                return $"quotes={await db.Quotes.CountAsync()}";
            case "POST /api/collections":
                return $"collections={await db.Collections.CountAsync()}";
            default:
            {
                // /api/quotes/5 -> itself; /api/collections/3/items[/7] -> /api/collections/3
                // HttpClient makes the URI absolute once the request is sent, so take only the path.
                Uri uri = request.RequestUri!;
                string path = uri.IsAbsoluteUri ? uri.AbsolutePath : uri.OriginalString;
                string[] parts = path.Split('/', StringSplitOptions.RemoveEmptyEntries);
                string resourceUrl = "/" + string.Join('/', parts.Take(3));
                HttpResponseMessage current = await _factory.CreateClient().GetAsync(resourceUrl);
                return $"{(int)current.StatusCode} {await current.Content.ReadAsStringAsync()}";
            }
        }
    }

    private static HttpStatusCode ExpectedSuccess(string endpoint) => endpoint switch
    {
        "POST /api/quotes" or "POST /api/collections" => HttpStatusCode.Created,
        "POST /api/collections/{id}/items" => HttpStatusCode.OK,
        _ => HttpStatusCode.NoContent // the two DELETEs
    };

    private async Task<int> CreateQuoteAsync(string token)
    {
        HttpResponseMessage response = await SendAsync(
            Json(HttpMethod.Post, "/api/quotes", new { author = "Seneca", text = "Luck is preparation meeting opportunity." }), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadIdAsync(response);
    }

    private async Task<int> CreateCollectionAsync(string token)
    {
        HttpResponseMessage response = await SendAsync(Json(HttpMethod.Post, "/api/collections", new { name = "Mine" }), token);
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        return await ReadIdAsync(response);
    }

    private async Task<string> LoginAsync(string email)
    {
        await _factory.CreateUserAsync(email, Password);
        HttpResponseMessage response = await _factory.CreateClient()
            .PostAsJsonAsync("/api/auth/login", new { email, password = Password });
        return (await ReadTokensAsync(response)).AccessToken;
    }

    /// <summary>A valid own token for an existing user, but without the "scope" claim.</summary>
    private async Task<string> CreateLocalTokenWithoutScopeAsync(string email)
    {
        await using AsyncServiceScope scope = _factory.Services.CreateAsyncScope();
        QuotesDbContext db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();
        int userId = await db.Users.Where(u => u.Email == email).Select(u => u.Id).SingleAsync();

        JwtOptions jwt = _factory.Services.GetRequiredService<IOptions<JwtOptions>>().Value;
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = jwt.Issuer,
            Audience = jwt.Audience,
            Claims = new Dictionary<string, object> { ["sub"] = userId.ToString(), ["email"] = email },
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(new SymmetricSecurityKey(jwt.GetSigningKeyBytes()), SecurityAlgorithms.HmacSha256)
        };
        return new JsonWebTokenHandler().CreateToken(descriptor);
    }

    private Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, string? bearerToken)
    {
        if (bearerToken is not null)
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearerToken);
        return _factory.CreateClient().SendAsync(request);
    }

    private static HttpRequestMessage Json(HttpMethod method, string path, object body)
    {
        return new HttpRequestMessage(method, path) { Content = JsonContent.Create(body) };
    }

    private static async Task<int> ReadIdAsync(HttpResponseMessage response)
    {
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return json.RootElement.GetProperty("id").GetInt32();
    }

    private static async Task<(string AccessToken, string RefreshToken)> ReadTokensAsync(HttpResponseMessage response)
    {
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using JsonDocument json = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return (json.RootElement.GetProperty("access_token").GetString()!,
                json.RootElement.GetProperty("refresh_token").GetString()!);
    }

    public void Dispose() => _factory.Dispose();
}
