using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// One real SQL Server 2022, in a Docker container, for the whole test run.
///
/// Started the first time any test asks for it, and stopped when the test process exits.
/// Testcontainers' "Ryuk" helper container also removes it if the process is killed, so a
/// crashed run doesn't leave SQL Server running.
///
/// Why not an xUnit ICollectionFixture? Every test class would then have to join one collection,
/// and xUnit runs the classes in a collection one after another, so the suite would lose its
/// parallelism. Here the classes still run in parallel, and each test host gets its own
/// database inside the shared server (see QuotesApiFactory), so nothing is shared but the
/// server process.
/// </summary>
public static class SqlServerContainer
{
    /// <summary>The image the assignment asks for. Pinned to the 2022 major version.</summary>
    public const string Image = "mcr.microsoft.com/mssql/server:2022-latest";

    // Lazy + Task: the first caller starts the container, every other caller (on any thread)
    // awaits that same start instead of starting a second container.
    private static readonly Lazy<Task<MsSqlContainer>> Container = new(StartAsync);

    /// <summary>A connection string for a new, not-yet-created database on the shared server.</summary>
    public static async Task<string> NewDatabaseConnectionStringAsync()
    {
        MsSqlContainer container = await Container.Value;
        var builder = new SqlConnectionStringBuilder(container.GetConnectionString())
        {
            // A unique name per test host. EF Core's MigrateAsync creates it on app startup.
            InitialCatalog = $"quotes_tests_{Guid.NewGuid():N}"
        };
        return builder.ConnectionString;
    }

    /// <summary>Deletes a test database when its test host is disposed (keeps the server small).</summary>
    public static void DropDatabase(string connectionString)
    {
        var target = new SqlConnectionStringBuilder(connectionString);
        string database = target.InitialCatalog;
        var master = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" };

        using var connection = new SqlConnection(master.ConnectionString);
        connection.Open();
        using SqlCommand command = connection.CreateCommand();
        // SINGLE_USER ... ROLLBACK IMMEDIATE closes any connection still open (e.g. from the pool),
        // otherwise DROP DATABASE fails with "currently in use". The name is ours (a GUID), not input.
        command.CommandText =
            $"IF DB_ID(N'{database}') IS NOT NULL BEGIN " +
            $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
            $"DROP DATABASE [{database}]; END";
        command.ExecuteNonQuery();
    }

    private static async Task<MsSqlContainer> StartAsync()
    {
        MsSqlContainer container = new MsSqlBuilder(Image).Build();
        await container.StartAsync();

        // Tear down after all tests: xUnit v2 has no "after the whole assembly" hook, so stop the
        // container when the test process ends.
        AppDomain.CurrentDomain.ProcessExit += (_, _) => container.DisposeAsync().AsTask().GetAwaiter().GetResult();

        return container;
    }
}
