using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace OrdersApi.Tests.Integration;

/// <summary>
/// Boots the real OrdersApi in memory (no network port) for integration tests.
/// Each factory instance gets its own SQLite file so tests never share data
/// with each other or with the developer's local database.
/// </summary>
public sealed class OrdersApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"orders-tests-{Guid.NewGuid():N}.db");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        // Program.cs reads "ConnectionStrings:OrdersDb"; this overrides it for the test run.
        builder.UseSetting("ConnectionStrings:OrdersDb", $"Data Source={_databasePath}");
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);

        // SQLite pools connections; clear the pool so the file can be deleted.
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        if (File.Exists(_databasePath))
        {
            File.Delete(_databasePath);
        }
    }
}
