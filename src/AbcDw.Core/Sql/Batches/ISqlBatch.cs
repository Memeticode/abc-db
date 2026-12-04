namespace AbcDw;

/// <summary>
/// A unit of work that is still open: commands and queries are run through it one at a time,
/// and nothing is kept until <see cref="CommitAsync"/> is called.
/// </summary>
/// <remarks>
/// <para>
/// Use it when what to do next depends on what a query returns, for example to read rows back
/// before deciding to keep a change. When the commands are known up front, use
/// <see cref="BatchCommand"/> instead.
/// </para>
/// <para>
/// The batch has the one <see cref="SqlContext"/> it was started with, for all of its commands.
/// Every command and query sees the changes of the commands before it. Disposing the batch
/// without committing undoes all of them. When a command or query fails, the batch is undone
/// at once and cannot be used again, so the database is left as it was before the batch started.
/// </para>
/// <para>
/// A batch runs one operation at a time. While it is open it holds locks on what it has
/// changed, so keep it short, and do not wait on the controller it came from for something
/// the batch has changed.
/// </para>
/// </remarks>
public interface ISqlBatch : IAsyncDisposable
{
    /// <summary>Applies a change as part of the batch.</summary>
    /// <exception cref="InvalidOperationException">The batch has been committed or undone.</exception>
    Task ExecuteAsync(ISqlCommand command, CancellationToken cancellationToken = default);

    /// <summary>
    /// Reads from the database as the batch has left it so far. A
    /// <see cref="PreviewBatchQuery"/> cannot be run inside a batch.
    /// </summary>
    /// <exception cref="InvalidOperationException">The batch has been committed or undone.</exception>
    Task<TResult> QueryAsync<TResult>(ISqlQuery<TResult> query, CancellationToken cancellationToken = default);

    /// <summary>Keeps every change the batch has made and ends it.</summary>
    /// <exception cref="InvalidOperationException">The batch has been committed or undone.</exception>
    Task CommitAsync(CancellationToken cancellationToken = default);
}
