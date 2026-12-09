using QuotesApi.Extensions;
using QuotesApi.Middleware;

var builder = WebApplication.CreateBuilder(args);

// Register database and repository services
builder.Services.AddInfrastructureServices(builder.Configuration);

// Bearer authentication with two token issuers, chosen per request by the token's "iss" claim:
//   - our own JWT from /api/auth/login (options from the "Jwt" section) for internal callers
//   - Entra ID access tokens (options from the "Entra" section) for SPA users
builder.Services.AddJwtAuthentication();

var app = builder.Build();

// Centralized exception handling. First, so it also catches errors from auth.
app.UseMiddleware<ExceptionHandlingMiddleware>();

// Who is calling (reads and validates the bearer token), then may they do this
// (.RequireAuthorization() on an endpoint). Must run before the endpoints.
app.UseAuthentication();
app.UseAuthorization();

// Apply EF Core migrations at startup. There is no HTTP request yet, so the token is the app's
// own "stopping" signal: Ctrl+C during a slow migration stops it instead of waiting.
await app.ApplyMigrationsAsync(app.Lifetime.ApplicationStopping);
await app.SeedDevelopmentUserAsync(app.Lifetime.ApplicationStopping);

// Register API endpoints
app.MapAuthEndpoints();
app.MapQuoteEndpoints();
app.MapCollectionEndpoints();

app.Run();
