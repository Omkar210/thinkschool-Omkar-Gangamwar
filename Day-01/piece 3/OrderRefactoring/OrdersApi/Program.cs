using LegacyShop;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://localhost:5080");

// The connection string lives in appsettings.json (and can be overridden, e.g. by tests).
string connectionString = builder.Configuration.GetConnectionString("OrdersDb")
    ?? throw new InvalidOperationException("Connection string 'OrdersDb' is not configured.");

// Scoped = one instance per HTTP request. DbContext must be scoped, and everything that
// depends on it (repository, service) is scoped too.
builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddScoped<IOrderRepository, OrderRepository>();
builder.Services.AddScoped<OrderService>();

// Validation rules are stateless, so one shared instance each (singleton) is enough.
// Registering several implementations of one interface lets OrderService receive them all as
// IEnumerable<IOrderValidationRule>, in registration order.
foreach (IOrderValidationRule rule in OrderValidationRules.CreateDefault())
{
    builder.Services.AddSingleton<IOrderValidationRule>(rule);
}

// Unhandled exceptions and bare error status codes become RFC 7807 ProblemDetails JSON.
builder.Services.AddProblemDetails();

var app = builder.Build();

app.UseExceptionHandler(new ExceptionHandlerOptions
{
    // In Development, ASP.NET Core *throws* BadHttpRequestException (status 400) for an unreadable
    // JSON body instead of writing the 400 itself. Keep that 400; everything else is a real 500.
    StatusCodeSelector = exception => exception is BadHttpRequestException badRequest
        ? badRequest.StatusCode
        : StatusCodes.Status500InternalServerError
});
app.UseStatusCodePages();

// Demo-only: recreate and seed the SQLite database on every start (unchanged from the original).
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureDeleted();
    db.Database.EnsureCreated();
}

app.MapOrderEndpoints();

app.Run();
