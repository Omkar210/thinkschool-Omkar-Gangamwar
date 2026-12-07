using LegacyShop;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

builder.WebHost.UseUrls("http://localhost:5080");

builder.Services.AddDbContext<AppDbContext>(options => options.UseSqlite("Data Source=legacyshop.db"));
builder.Services.AddScoped<OrderController>();

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    db.Database.EnsureDeleted();
    db.Database.EnsureCreated();
}

OrderController.MapRoutes(app);

app.Run();
