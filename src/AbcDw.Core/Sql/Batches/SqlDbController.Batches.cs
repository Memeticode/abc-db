using System.Data.Common;

namespace AbcDw;

// Running several commands as one unit and previewing them.
public abstract partial class SqlDbController
{
    private const string AttemptSavepoint = "abcdw_attempt";

    /// <summary>
    /// The connection and transaction a batch runs on, and the SQL statements it has run so far.
    /// </summary>
    private sealed class Session(DbConnection connection, DbTransaction transaction)
    {
        public DbConnection Connection { get; } = connection;
        public DbTransaction Transaction { get; } = transaction;
        public List<string> Statements { get; } = [];
    }

    /// <summary>
    /// The batch the current call is part of, if any. While it is set, every statement the
    /// controller runs goes through the batch's connection and transaction, so each command
    /// sees the changes of the commands before it.
    /// </summary>
    private readonly AsyncLocal<Session?> _session = new();

    /// <summary>The connection of the batch the current call is part of, or null outside a batch.</summary>
    protected DbConnection? BatchConnection => _session.Value?.Connection;

    /// <summary>The transaction of the batch the current call is part of, or null outside a batch.</summary>
    protected DbTransaction? BatchTransaction => _session.Value?.Transaction;

    private async Task ExecuteBatchAsync(BatchCommand batch, CancellationToken cancellationToken)
    {
        var (preview, error) = await RunBatchAsync(batch.Commands, commit: true, cancellationToken);
        if (preview.Failure is { } failure)
        {
            throw new SqlBatchException(failure, batch.Flatten().Count, error!);
        }
    }

    /// <summary>
    /// Runs the commands in one transaction, then commits it or rolls it back. The transaction
    /// is always rolled back when a command fails.
    /// </summary>
    private async Task<(SqlBatchPreview Preview, Exception? Error)> RunBatchAsync(
        IReadOnlyList<ISqlCommand> commands, bool commit, CancellationToken cancellationToken)
    {
        var flat = new BatchCommand(commands).Flatten();
        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var session = new Session(connection, transaction);
        _session.Value = session;

        var steps = new List<SqlBatchStep>();
        SqlBatchFailure? failure = null;
        Exception? error = null;
        try
        {
            for (var i = 0; i < flat.Count && failure is null; i++)
            {
                var firstStatement = session.Statements.Count;
                try
                {
                    await ExecuteAsync(flat[i], cancellationToken);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    error = e;
                    failure = new SqlBatchFailure(i, flat[i], e.Message);
                }

                steps.Add(new SqlBatchStep(
                    flat[i],
                    SqlCommandDescriptions.Describe(flat[i]),
                    session.Statements.Skip(firstStatement).ToArray()));
            }

            if (failure is null && commit)
            {
                await transaction.CommitAsync(cancellationToken);
            }
            else
            {
                try
                {
                    await transaction.RollbackAsync(CancellationToken.None);
                }
                catch (InvalidOperationException)
                {
                    // Some engines roll the transaction back themselves after a severe error.
                }
            }
        }
        finally
        {
            _session.Value = null;
        }

        return (new SqlBatchPreview { Steps = steps, Failure = failure }, error);
    }

    /// <summary>
    /// Runs a statement that is allowed to fail with one specific database error.
    /// </summary>
    /// <param name="sql">The statement to run.</param>
    /// <param name="isAllowedError">Tells whether an exception is the error that is allowed.</param>
    /// <param name="cancellationToken">Cancels the statement.</param>
    /// <returns>False when the statement failed with that error; any other failure is thrown.</returns>
    /// <remarks>
    /// Inside a batch the attempt is wrapped in a savepoint that can be rolled back on its own,
    /// so a failed attempt leaves nothing behind and the batch can go on.
    /// </remarks>
    protected async Task<bool> TryRunAsync(
        string sql, Func<Exception, bool> isAllowedError, CancellationToken cancellationToken)
    {
        var session = _session.Value;
        if (session is null)
        {
            try
            {
                await RunAsync(sql, cancellationToken);
                return true;
            }
            catch (Exception e) when (isAllowedError(e))
            {
                return false;
            }
        }

        await SaveAsync(session.Transaction, AttemptSavepoint, cancellationToken);
        var logged = session.Statements.Count;
        try
        {
            await RunAsync(sql, cancellationToken);
            await ReleaseAsync(session.Transaction, AttemptSavepoint, cancellationToken);
            return true;
        }
        catch (Exception e) when (isAllowedError(e))
        {
            await RollbackToAsync(session.Transaction, AttemptSavepoint, cancellationToken);

            // The attempt did not happen as far as the batch is concerned, so it is not listed.
            session.Statements.RemoveRange(logged, session.Statements.Count - logged);
            return false;
        }
    }

    /// <summary>Marks a point in a transaction that it can be rolled back to.</summary>
    protected abstract Task SaveAsync(DbTransaction transaction, string savepoint, CancellationToken cancellationToken);

    /// <summary>Undoes what a transaction did since a savepoint, and keeps the transaction open.</summary>
    protected abstract Task RollbackToAsync(
        DbTransaction transaction, string savepoint, CancellationToken cancellationToken);

    /// <summary>Forgets a savepoint that is no longer needed. Engines without such a step do nothing.</summary>
    protected virtual Task ReleaseAsync(DbTransaction transaction, string savepoint, CancellationToken cancellationToken) =>
        Task.CompletedTask;
}
