using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Register database and repository services
builder.Services.AddInfrastructureServices(builder.Configuration);

var app = builder.Build();

// Centralized exception handling
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Apply EF Core migrations at startup
await app.ApplyMigrationsAsync();

// Register API endpoints
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();