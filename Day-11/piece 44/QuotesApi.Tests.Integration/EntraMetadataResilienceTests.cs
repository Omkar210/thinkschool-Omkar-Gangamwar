using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using QuotesApi.Extensions;
using QuotesApi.Resilience;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// The unit tests prove the pipeline works; these prove it is actually in the path. The real app
/// runs with its real Entra bearer handler, which downloads Entra's metadata the way production
/// does (the other integration tests skip that by handing the handler the metadata directly).
/// Only the network under it is replaced: a fake Entra that can fail.
///
/// If someone removed the one line that gives the bearer handler the resilient client, the first
/// test would fail: no retry would happen, so the first 503 would reach the user.
/// </summary>
public sealed class EntraMetadataResilienceTests : IDisposable
{
    private readonly FakeEntraServer _entra = new();
    private QuotesApiFactory? _factory;

    [Fact]
    public async Task EntraMetadata_FailsOnce_ThenTheRequestStillSucceeds()
    {
        _entra.FailFirstMetadataRequests = 1;

        HttpResponseMessage response = await PostQuoteAsync();

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        // One request that failed with 503, one retry that worked.
        Assert.Equal(2, _entra.MetadataRequests);
    }

    [Fact]
    public async Task EntraMetadataDown_TokenIsRejected_AndTheCircuitStopsFurtherCalls()
    {
        _entra.FailFirstMetadataRequests = int.MaxValue;

        HttpResponseMessage first = await PostQuoteAsync();
        int callsAfterFirstRequest = _entra.MetadataRequests;
        HttpResponseMessage second = await PostQuoteAsync();

        // Never accepted: a token that can't be checked is not trusted. KNOWN LIMITATION, found by
        // this test: the JwtBearer handler absorbs the download failure and answers 401
        // "The signature key was not found", so a valid user is told their token is invalid
        // while the real cause (Entra unreachable) only shows in the logs. A 503 would be more
        // honest; see docs/polly-resilience.md. If that is ever fixed, update this assertion.
        Assert.Equal(HttpStatusCode.Unauthorized, first.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, second.StatusCode);
        Assert.Contains("invalid_token", first.Headers.WwwAuthenticate.ToString());
        // First request: 1 try + 3 retries. Then the circuit is open, so the second request
        // never reaches Entra.
        Assert.Equal(4, callsAfterFirstRequest);
        Assert.Equal(callsAfterFirstRequest, _entra.MetadataRequests);
    }

    private async Task<HttpResponseMessage> PostQuoteAsync()
    {
        _factory ??= new QuotesApiFactory(new SystemClock(), services =>
        {
            // The factory gave the bearer handler its metadata directly; take that away so it has
            // to download it, through the real resilient client.
            services.Configure<JwtBearerOptions>(AuthServiceExtensions.EntraScheme, options => options.Configuration = null);
            services.AddHttpClient(EntraMetadataHttpClient.Name).ConfigurePrimaryHttpMessageHandler(() => _entra);
            // Retry quickly: the test is about whether it retries, not how long it waits.
            services.Configure<EntraHttpResilienceOptions>(options => options.RetryBaseDelay = TimeSpan.FromMilliseconds(1));
        });

        HttpClient client = _factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", FakeEntra.CreateAccessToken());
        return await client.PostAsJsonAsync("/api/quotes", new { author = "Grace Hopper", text = "A ship in port is safe, but that is not what ships are built for." });
    }

    public void Dispose() => _factory?.Dispose();

    /// <summary>Serves Entra's two documents (discovery and signing keys), failing with 503 on demand.</summary>
    private sealed class FakeEntraServer : HttpMessageHandler
    {
        private int _metadataRequests;

        public int FailFirstMetadataRequests { get; set; }
        public int MetadataRequests => Volatile.Read(ref _metadataRequests);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string path = request.RequestUri!.AbsolutePath;

            if (path.EndsWith("/.well-known/openid-configuration", StringComparison.Ordinal))
            {
                int number = Interlocked.Increment(ref _metadataRequests);
                if (number <= FailFirstMetadataRequests)
                    return Task.FromResult(new HttpResponseMessage(HttpStatusCode.ServiceUnavailable));

                return Task.FromResult(Json(new
                {
                    issuer = FakeEntra.IssuerV2,
                    jwks_uri = $"https://login.microsoftonline.com/{FakeEntra.TenantId}/discovery/v2.0/keys"
                }));
            }

            if (path.EndsWith("/discovery/v2.0/keys", StringComparison.Ordinal))
            {
                var parameters = FakeEntra.SigningKey.Rsa.ExportParameters(includePrivateParameters: false);
                return Task.FromResult(Json(new
                {
                    keys = new[]
                    {
                        new
                        {
                            kty = "RSA", use = "sig", alg = "RS256", kid = FakeEntra.SigningKey.KeyId,
                            n = Base64UrlEncoder.Encode(parameters.Modulus),
                            e = Base64UrlEncoder.Encode(parameters.Exponent)
                        }
                    }
                }));
            }

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
        }

        private static HttpResponseMessage Json(object body) =>
            new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(body), System.Text.Encoding.UTF8, "application/json") };
    }
}
