using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Holds back the FIRST SQL command whose text matches, right before EF sends it, until the test
/// calls <see cref="Release"/>. Every later matching command runs normally. That lets a test put
/// two requests in an exact order: request A is frozen just before its write, request B runs
/// from start to finish, then A continues and finds the world changed under it.
/// </summary>
public sealed class PauseFirstMatchingCommandInterceptor(Func<string, bool> matches) : DbCommandInterceptor
{
    /// <summary>Upper bound for every wait, so a broken test fails with a message instead of hanging.</summary>
    public static readonly TimeSpan MaxWait = TimeSpan.FromSeconds(30);

    private readonly TaskCompletionSource _reached = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TaskCompletionSource _released = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private int _alreadyPaused;

    /// <summary>Completes when the first matching command is paused.</summary>
    public Task Reached => _reached.Task;

    /// <summary>Lets the paused command continue.</summary>
    public void Release() => _released.TrySetResult();

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await PauseIfFirstMatchAsync(command);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command, CommandEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await PauseIfFirstMatchAsync(command);
        return result;
    }

    private async Task PauseIfFirstMatchAsync(DbCommand command)
    {
        if (!matches(command.CommandText))
            return;

        // Interlocked: two requests can reach here at the same moment; exactly one may pause.
        if (Interlocked.Exchange(ref _alreadyPaused, 1) == 1)
            return;

        _reached.TrySetResult();
        await _released.Task.WaitAsync(MaxWait);
    }
}
