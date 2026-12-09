using Microsoft.EntityFrameworkCore;
using QuotesApi.Data;
using QuotesApi.Repositories;
using QuotesApi.Time;
using QuotesApi.Validation;

namespace QuotesApi.Extensions;

public static class InfrastructureServiceExtensions
{
    public static IServiceCollection AddInfrastructureServices(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Quotes") ?? "Data Source=quotes.db";

        // SINGLETON - one instance for the whole life of the app.
        // Only for things with no per-request state that are safe to share across threads.
        // A singleton must never depend on a scoped service (e.g. the DbContext): it would keep
        // the first request's instance forever ("captive dependency").
        services.AddSingleton<IClock, SystemClock>();

        // SCOPED - one instance per HTTP request, shared by everything in that request.
        // DbContext is scoped (it is not thread-safe and tracks changes for one unit of work),
        // so the repositories that use it are scoped too.
        services.AddDbContext<QuotesDbContext>(options => options.UseSqlite(connectionString));
        services.AddScoped<IQuoteRepository, QuoteRepository>();
        services.AddScoped<ICollectionRepository, CollectionRepository>();

        // TRANSIENT - a new instance every time it is resolved.
        // For cheap, stateless helpers where sharing buys nothing.
        services.AddTransient<CreateQuoteRequestValidator>();

        return services;
    }

    public static async Task ApplyMigrationsAsync(this WebApplication app, CancellationToken cancellationToken)
    {
        await using var scope = app.Services.CreateAsyncScope();

        var db = scope.ServiceProvider.GetRequiredService<QuotesDbContext>();

        await db.Database.MigrateAsync(cancellationToken);
    }
}