using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Counts the SQL commands EF Core sends, and keeps their text. Counting is switched on only
/// around the request being measured, so the test's own setup requests are not counted.
/// This is the test-side version of what Jaeger showed: one SQL span per command.
/// </summary>
public sealed class CountingCommandInterceptor : DbCommandInterceptor
{
    private readonly List<string> _commands = new();
    private readonly object _lock = new();

    public bool IsCounting { get; set; }

    public IReadOnlyList<string> Commands
    {
        get { lock (_lock) return _commands.ToList(); }
    }

    public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        if (IsCounting)
        {
            lock (_lock) _commands.Add(command.CommandText);
        }

        return ValueTask.FromResult(result);
    }
}
