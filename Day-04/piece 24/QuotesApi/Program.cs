using Microsoft.AspNetCore.Authorization;
using QuotesApi.Auth;
using QuotesApi.Extensions;
using QuotesApi.Middleware;
using Serilog;

var builder = WebApplication.CreateBuilder(args);

// Serilog replaces the default logger: every ILogger<T> in the app now writes through it.
//   - levels per category and the sinks (console) come from the "Serilog" section of
//     appsettings.json / appsettings.{Environment}.json,
//   - ReadFrom.Services adds any sink registered in DI (the tests add one that captures events),
//   - FromLogContext adds properties pushed for the current request, i.e. TraceIdLoggingMiddleware's TraceId.
// preserveStaticLogger: each host gets its own logger and never replaces Serilog's global
// static one, so the test hosts that run in parallel cannot write into each other's logs.
builder.Services.AddSerilog(
    (services, configuration) => configuration
        .ReadFrom.Configuration(builder.Configuration)
        .ReadFrom.Services(services)
        .Enrich.FromLogContext(),
    preserveStaticLogger: true);

// OpenTelemetry traces: request -> EF Core / HttpClient / our own spans (see TelemetryServiceExtensions).
builder.Services.AddTracing(builder.Configuration);

// Register database and repository services
builder.Services.AddInfrastructureServices(builder.Configuration);

// Bearer authentication with two token issuers, chosen per request by the token's "iss" claim:
//   - our own JWT from /api/auth/login (options from the "Jwt" section) for internal callers
//   - Entra ID access tokens (options from the "Entra" section) for SPA users
builder.Services.AddJwtAuthentication();

// Authorization: named policies. Endpoints ask for a policy, never for a role or a claim, so
// "who may edit quotes" can change here without touching any endpoint. Every POST/PUT/PATCH/
// DELETE outside /api/auth must name one; SecurityMatrixTests fails the build if one doesn't.
builder.Services.AddAuthorizationBuilder()
    // Claim-based: the token must grant the quotes.write scope (Entra "scp" or our "scope").
    // RequireAssertion instead of RequireClaim: see QuotePolicies.HasScope for why.
    .AddPolicy(QuotePolicies.CanEditQuotes, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => QuotePolicies.HasScope(context.User, QuotePolicies.WriteScope)))
    // Same rule today, separate name: if collections ever get their own scope, only this changes.
    .AddPolicy(QuotePolicies.CanEditCollections, policy => policy
        .RequireAuthenticatedUser()
        .RequireAssertion(context => QuotePolicies.HasScope(context.User, QuotePolicies.WriteScope)))
    // Resource-based: need the loaded quote/collection, so endpoints check them with
    // IAuthorizationService. One requirement + handler serves both (IOwnedResource).
    .AddPolicy(QuotePolicies.CanDeleteOwnQuote, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new ResourceOwnerRequirement()))
    .AddPolicy(QuotePolicies.CanChangeOwnCollection, policy => policy
        .RequireAuthenticatedUser()
        .AddRequirements(new ResourceOwnerRequirement()));

// The authorization system finds handlers in DI. Singleton: it keeps no state and only
// depends on a logger (itself a singleton).
builder.Services.AddSingleton<IAuthorizationHandler, ResourceOwnerAuthorizationHandler>();

var app = builder.Build();

// First: from here on, every log line of the request carries its TraceId.
app.UseMiddleware<TraceIdLoggingMiddleware>();

// One summary line per request (method, path, status, time). It replaces the per-request
// Information lines of Microsoft.AspNetCore, which appsettings turns down to Warning. Inside the
// TraceId middleware, so the summary carries the id; outside exception handling, so it logs the
// final status (e.g. 400 or 500), not the exception. Logger: this host's own (see AddSerilog).
app.UseSerilogRequestLogging(options => options.Logger = app.Services.GetRequiredService<Serilog.ILogger>());

// Centralized exception handling. Before auth, so it also catches errors from auth.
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
