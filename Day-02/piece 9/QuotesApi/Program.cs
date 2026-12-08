using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Register database and repository services
builder.Services.AddInfrastructureServices(builder.Configuration);

var app = builder.Build();

// Centralized exception handling
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Apply EF Core migrations at startup. There is no HTTP request yet, so the token is the app's
// own "stopping" signal: Ctrl+C during a slow migration stops it instead of waiting.
await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);

// Register API endpoints
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();