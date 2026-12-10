using System.Net;
using System.Text;
using Azure;
using Azure.Core;
using Azure.Core.Pipeline;
using Azure.Security.KeyVault.Secrets;
using FluentAssertions;
using Microsoft.Extensions.Configuration;
using QuotesApi.Extensions;

namespace QuotesApi.Tests.Unit;

/// <summary>
/// Loading the App Insights connection string from Key Vault, against a fake vault: a handler
/// that answers like the real service (including its 401 "challenge" before accepting a bearer
/// token) and a fake credential. No network, no Azure account.
/// </summary>
public class KeyVaultConfigurationExtensionsTests
{
    private const string VaultUri = "https://kv-test.vault.azure.net/";
    private const string SecretName = "ApplicationInsights--ConnectionString";
    private const string ConnectionString =
        "InstrumentationKey=00000000-0000-0000-0000-000000000000;IngestionEndpoint=https://example.invalid/";

    [Fact]
    public void SecretNamedWithDoubleDash_BecomesAColonKey_FetchedFromTheVaultWithABearerToken()
    {
        var vault = new FakeVault(HttpStatusCode.OK);

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddKeyVaultSecrets(VaultUri, new FakeCredential(), vault.ClientOptions())
            .Build();

        // "--" in a secret name (Key Vault names cannot contain ":") is "section:key" in configuration.
        configuration["ApplicationInsights:ConnectionString"].Should().Be(ConnectionString);
        vault.Hosts.Should().OnlyContain(host => host == "kv-test.vault.azure.net");
        vault.BearerTokens.Should().Contain("fake-token");
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void NoVaultUri_DoesNothing_AndNeverCallsTheVault(string? vaultUri)
    {
        // Local development and tests have no vault: the app must start without one.
        var vault = new FakeVault(HttpStatusCode.OK);

        IConfigurationRoot configuration = new ConfigurationBuilder()
            .AddKeyVaultSecrets(vaultUri, new FakeCredential(), vault.ClientOptions())
            .Build();

        vault.Hosts.Should().BeEmpty();
        configuration["ApplicationInsights:ConnectionString"].Should().BeNull();
    }

    [Theory]
    [InlineData("http://kv-test.vault.azure.net/")]
    [InlineData("kv-test.vault.azure.net")]
    [InlineData("not a uri")]
    public void VaultUriThatIsNotAnAbsoluteHttpsUrl_FailsAtStartupWithAClearMessage(string vaultUri)
    {
        // A secret must never travel over plain http, and a typo should not silently mean "no vault".
        Action act = () => new ConfigurationBuilder()
            .AddKeyVaultSecrets(vaultUri, new FakeCredential(), new FakeVault(HttpStatusCode.OK).ClientOptions());

        act.Should().Throw<InvalidOperationException>().WithMessage("*KeyVault:Uri*https*");
    }

    [Fact]
    public void VaultThatRefusesAccess_FailsStartup_InsteadOfRunningSilentlyWithoutTelemetry()
    {
        // 403 = the identity has no "Key Vault Secrets User" role. Better to learn it at deploy
        // time than to find, during an incident, that nothing was ever reported.
        var vault = new FakeVault(HttpStatusCode.Forbidden);

        Action act = () => new ConfigurationBuilder()
            .AddKeyVaultSecrets(VaultUri, new FakeCredential(), vault.ClientOptions())
            .Build();

        act.Should().Throw<RequestFailedException>().Which.Status.Should().Be(403);
    }

    [Fact]
    public void NoConnectionStringIsCommittedInAnyAppsettingsFile()
    {
        // "Never hardcoded": the shipped settings files must not contain an App Insights
        // connection string. It lives in Key Vault (or an environment variable).
        string apiFolder = FindApiProjectFolder();

        foreach (string file in Directory.GetFiles(apiFolder, "appsettings*.json"))
        {
            string text = File.ReadAllText(file);
            text.Should().NotContain("InstrumentationKey", $"{Path.GetFileName(file)} must not hold the connection string");
            text.Should().NotContain("IngestionEndpoint", $"{Path.GetFileName(file)} must not hold the connection string");
        }
    }

    private static string FindApiProjectFolder()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "QuotesApi");
            if (File.Exists(Path.Combine(candidate, "appsettings.json")))
                return candidate;
        }

        throw new DirectoryNotFoundException("QuotesApi/appsettings.json was not found above the test output folder.");
    }

    /// <summary>Returns a fixed token, like Azure.Identity would after "az login".</summary>
    private sealed class FakeCredential : TokenCredential
    {
        public override AccessToken GetToken(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new("fake-token", DateTimeOffset.UtcNow.AddHours(1));

        public override ValueTask<AccessToken> GetTokenAsync(TokenRequestContext requestContext, CancellationToken cancellationToken) =>
            new(GetToken(requestContext, cancellationToken));
    }

    /// <summary>
    /// A stand-in for https://kv-test.vault.azure.net. Like the real service it first answers an
    /// unauthenticated request with 401 + a challenge naming the resource; the Azure SDK then
    /// gets a token from the credential and repeats the request with "Authorization: Bearer ...".
    /// </summary>
    private sealed class FakeVault(HttpStatusCode afterChallenge) : HttpMessageHandler
    {
        public List<string> Hosts { get; } = [];
        public List<string> BearerTokens { get; } = [];

        public SecretClientOptions ClientOptions() => new()
        {
            Transport = new HttpClientTransport(new HttpClient(this)),
            Retry = { MaxRetries = 0 }
        };

        // The configuration provider loads secrets synchronously, so both entry points are needed.
        protected override HttpResponseMessage Send(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Answer(request);

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(Answer(request));

        private HttpResponseMessage Answer(HttpRequestMessage request)
        {
            Hosts.Add(request.RequestUri!.Host);

            if (request.Headers.Authorization is not { Scheme: "Bearer" } bearer)
            {
                var challenge = new HttpResponseMessage(HttpStatusCode.Unauthorized);
                challenge.Headers.TryAddWithoutValidation(
                    "WWW-Authenticate",
                    "Bearer authorization=\"https://login.microsoftonline.com/00000000-0000-0000-0000-000000000000\", resource=\"https://vault.azure.net\"");
                return challenge;
            }

            BearerTokens.Add(bearer.Parameter!);

            if (afterChallenge != HttpStatusCode.OK)
                return new HttpResponseMessage(afterChallenge) { Content = Json("""{"error":{"code":"Forbidden","message":"denied"}}""") };

            string path = request.RequestUri.AbsolutePath.TrimEnd('/');
            string body = path switch
            {
                // List the secrets (names and whether they are enabled), then fetch each one.
                "/secrets" => $$$"""{"value":[{"id":"{{{VaultUri}}}secrets/{{{SecretName}}}","attributes":{"enabled":true}}]}""",
                _ when path == $"/secrets/{SecretName}" =>
                    $$$"""{"value":"{{{ConnectionString}}}","id":"{{{VaultUri}}}secrets/{{{SecretName}}}/v1","attributes":{"enabled":true}}""",
                _ => """{"error":{"code":"NotFound","message":"unexpected path"}}"""
            };

            return new HttpResponseMessage(HttpStatusCode.OK) { Content = Json(body) };
        }

        private static StringContent Json(string text) => new(text, Encoding.UTF8, "application/json");
    }
}
