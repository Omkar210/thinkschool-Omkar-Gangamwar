using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace QuotesApi.Tests.Integration;

/// <summary>
/// Pauses the SQL command that inserts a collection item, right as EF is about to send it to the
/// database, and waits for the cancellation token EF was given. That lets a test cancel a request
/// at an exact point in the middle of SaveChanges.
///
/// The wait uses the token EF passes to the interceptor. If any layer (endpoint, repository,
/// SaveChangesAsync) dropped the request's token, EF would get CancellationToken.None, the wait
/// would never end, and the test would time out. So this also proves the token reached EF.
/// </summary>
public sealed class PauseOnCollectionItemInsertInterceptor : DbCommandInterceptor
{
    private readonly TaskCompletionSource _reachedInsert =
        new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>How long to wait for cancellation before deciding the token never arrived.</summary>
    public static readonly TimeSpan MaxPause = TimeSpan.FromSeconds(10);

    /// <summary>Only pause while armed, so the test's own setup requests run normally.</summary>
    public bool IsArmed { get; set; }

    /// <summary>Completes when a request has reached the insert and is paused there.</summary>
    public Task ReachedInsert => _reachedInsert.Task;

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<DbDataReader> result,
        CancellationToken cancellationToken = default)
    {
        await PauseIfCollectionItemInsertAsync(command, cancellationToken);
        return result;
    }

    public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
        DbCommand command,
        CommandEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        await PauseIfCollectionItemInsertAsync(command, cancellationToken);
        return result;
    }

    private static bool IsCollectionItemInsert(string sql) =>
        sql.Contains("INSERT INTO [CollectionItems]", StringComparison.Ordinal) ||
        sql.Contains("INSERT INTO \"CollectionItems\"", StringComparison.Ordinal);

    private async Task PauseIfCollectionItemInsertAsync(DbCommand command, CancellationToken cancellationToken)
    {
        // SQL Server writes INSERT INTO [CollectionItems]; SQLite wrote INSERT INTO "CollectionItems".
        // Match either quoting, so the pause can't silently stop happening if the provider changes.
        if (!IsArmed || !IsCollectionItemInsert(command.CommandText))
        {
            return;
        }

        _reachedInsert.TrySetResult();

        // Wait for the token to be cancelled, but not forever: if a layer dropped the token,
        // it is never cancelled, and the test should fail with a clear message, not hang.
        Task waitForCancellation = Task.Delay(Timeout.Infinite, cancellationToken);
        Task firstToFinish = await Task.WhenAny(waitForCancellation, Task.Delay(MaxPause));

        if (firstToFinish != waitForCancellation)
        {
            throw new InvalidOperationException(
                $"The insert was not cancelled within {MaxPause.TotalSeconds} seconds. " +
                "The request's CancellationToken did not reach EF Core: a layer dropped it.");
        }

        await waitForCancellation; // throws TaskCanceledException, like a real cancelled query
    }
}
