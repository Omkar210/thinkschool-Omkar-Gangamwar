using Microsoft.Extensions.DependencyInjection;
using QuotesApi.Repositories;
using QuotesApi.Time;
using QuotesApi.Validation;

namespace QuotesApi.Tests;

/// <summary>
/// Proves the three lifetimes behave as registered, using the app's real container.
/// A "scope" here stands in for one HTTP request.
/// </summary>
public sealed class ServiceLifetimeTests : IDisposable
{
    private readonly QuotesApiFactory _factory = new(new SystemClock());

    [Fact]
    public void RegisteredServices_HaveSingletonScopedAndTransientLifetimes()
    {
        IServiceProvider root = _factory.Services;
        using IServiceScope requestA = root.CreateScope();
        using IServiceScope requestB = root.CreateScope();

        // Singleton: the same clock instance in every request.
        Assert.Same(
            requestA.ServiceProvider.GetRequiredService<IClock>(),
            requestB.ServiceProvider.GetRequiredService<IClock>());

        // Scoped: same repository within one request, a different one in another request.
        Assert.Same(
            requestA.ServiceProvider.GetRequiredService<IQuoteRepository>(),
            requestA.ServiceProvider.GetRequiredService<IQuoteRepository>());
        Assert.NotSame(
            requestA.ServiceProvider.GetRequiredService<IQuoteRepository>(),
            requestB.ServiceProvider.GetRequiredService<IQuoteRepository>());

        // Transient: a new validator every time, even within one request.
        Assert.NotSame(
            requestA.ServiceProvider.GetRequiredService<CreateQuoteRequestValidator>(),
            requestA.ServiceProvider.GetRequiredService<CreateQuoteRequestValidator>());
    }

    public void Dispose() => _factory.Dispose();
}
