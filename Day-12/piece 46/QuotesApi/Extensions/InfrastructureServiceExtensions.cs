using Microsoft.EntityFrameworkCore;
using QuotesApi.Commands;
using QuotesApi.Data;
using QuotesApi.Queries;
using QuotesApi.Repositories;
using QuotesApi.Time;

namespace QuotesApi.Extensions;

public static class InfrastructureServiceExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        // SQL Server. The connection string contains a password, so it is never in appsettings:
        // user-secrets locally, an environment variable (ConnectionStrings__Quotes) elsewhere,
        // and the Testcontainers container in the integration tests. No silent fallback.
        string connectionString = configuration.GetConnectionString("Quotes")
            ?? throw new InvalidOperationException(
                "ConnectionStrings:Quotes is not set. For local development run SQL Server in Docker " +
                "(see docs/sql-server-testcontainers.md) and set it with " +
                "'dotnet user-secrets set ConnectionStrings:Quotes \"Server=localhost,1433;Database=Quotes;User Id=sa;Password=<pw>;TrustServerCertificate=True\"'.");

        // SINGLETON - one instance for the whole life of the app.
        // Only for things with no per-request state that are safe to share across threads.
        // A singleton must never depend on a scoped service (e.g. the DbContext): it would keep
        // the first request's instance forever ("captive dependency").
        services.AddSingleton<IClock, SystemClock>();

        // SCOPED - one instance per HTTP request, shared by everything in that request.
        // DbContext is scoped (it is not thread-safe and tracks changes for one unit of work),
        // so the repositories that use it are scoped too.
        services.AddDbContext<QuotesDbContext>(options => options.UseSqlServer(connectionString));
        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();

        // Day 12: command handlers (the write side of Collections). Scoped, because they use the
        // scoped repositories. A plain class per command, injected straight into the endpoint.
        services.AddScoped<CreateCollectionHandler>();
        services.AddScoped<AddCollectionItemHandler>();
        services.AddScoped<RemoveCollectionItemHandler>();

        // Day 12: query handler (the read side). It uses the scoped DbContext directly.
        services.AddScoped<GetCollectionQuotesHandler>();

        // Day 12 / piece 46: the same query written with Dapper, for the EF-vs-Dapper comparison.
        // Not used by any endpoint.
        services.AddScoped<GetCollectionQuotesDapperHandler>();

        // No transient service here: the only one, CreateQuoteRequestValidator, was removed when
        // its rules moved into Quote.Create (Day-02/piece 11). Day-02/piece 8 shows all three.

        return services;
    }

    public static async Task ApplyMigrationsAsync(this WebApplication app, CancellationToken cancellationToken)
    {
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync(cancellationToken);
    }
}