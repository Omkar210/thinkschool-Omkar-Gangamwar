using Azure;
using Azure.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using QuotesApi.Time;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Program.cs really reads Key Vault: a host started with KeyVault:Uri set contacts that vault
/// during startup. (KeyVaultConfigurationExtensionsTests covers what the extension does with a
/// fake vault; this covers that the app calls it.) Nothing listens on 127.0.0.1:1, so the vault
/// read fails, and the startup failure is the proof.
/// </summary>
public sealed class KeyVaultStartupTests
{
    [Fact]
    public void WithAKeyVaultUri_StartupReadsTheVault_AndFailsWhenItCannotBeReached()
    {
        using var factory = new QuotesApiFactory(new SystemClock());
        WebApplicationFactory<Program> app = factory.WithWebHostBuilder(
            builder => builder.UseSetting("KeyVault:Uri", "https://127.0.0.1:1/"));

        Exception failure = Assert.ThrowsAny<Exception>(() => app.CreateClient());

        // The failure comes from the vault request (Azure SDK or the socket under it), not from
        // some unrelated startup problem.
        Assert.Contains(Chain(failure), e => e is RequestFailedException or HttpRequestException or AuthenticationFailedException);
    }

    private static IEnumerable<Exception> Chain(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
        {
            yield return exception;

            if (exception is AggregateException aggregate)
            {
                foreach (Exception inner in aggregate.InnerExceptions.SelectMany(Chain))
                    yield return inner;
            }
        }
    }
}
