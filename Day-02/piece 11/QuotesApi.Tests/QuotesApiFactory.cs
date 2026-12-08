using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using QuotesApi.Time;

namespace QuotesApi.Tests;

/// <summary>
/// Runs the real QuotesApi in memory with test-only changes: a private SQLite file, the given
/// IClock in place of SystemClock, and any extra service changes a test passes in.
/// </summary>
public sealed class QuotesApiFactory(
    IClock clock,
    Action<IServiceCollection>? configureTestServices = null,
    string environmentName = "Development") : WebApplicationFactory<Program>
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"quotes-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Development by default (it turns on scope validation). A test that depends on how the
        // app behaves in production passes "Production", which also removes the Developer
        // Exception Page.
        builder.UseEnvironment(environmentName);
        builder.UseSetting("ConnectionStrings:Quotes", $"Data Source={_databasePath}");

        // Runs after Program.cs registered its services: swap the production clock for ours.
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IClock>();
            services.AddSingleton(clock);

            configureTestServices?.Invoke(services);
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }
}
