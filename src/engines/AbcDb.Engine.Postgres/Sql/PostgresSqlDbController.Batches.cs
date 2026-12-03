using System.Data;
using Npgsql;
using static AbcDb.Engine.Postgres.PostgresSql;

namespace AbcDb.Engine.Postgres;

// Running several commands as one unit, previewing them, and describing queries.
public sealed partial class PostgresSqlDbController
{
    private const string AttemptSavepoint = "abcdb_attempt";

    /// <summary>
    /// The connection and transaction a batch runs on, and the SQL statements it has run so far.
    /// </summary>
    private sealed class Session(NpgsqlConnection connection, NpgsqlTransaction transaction)
    {
        public NpgsqlConnection Connection { get; } = connection;
        public NpgsqlTransaction Transaction { get; } = transaction;
        public List<string> Statements { get; } = [];
    }

    /// <summary>
    /// The batch the current call is part of, if any. While it is set, every statement the
    /// controller runs goes through the batch's connection and transaction, so each command
    /// sees the changes of the commands before it.
    /// </summary>
    private readonly AsyncLocal<Session?> _session = new();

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
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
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
                await transaction.RollbackAsync(CancellationToken.None);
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
    /// <returns>False when the statement failed with that error; any other failure is thrown.</returns>
    /// <remarks>
    /// PostgreSQL refuses further statements in a transaction after an error, so inside a batch
    /// the attempt is wrapped in a savepoint that can be rolled back on its own.
    /// </remarks>
    private async Task<bool> TryRunAsync(string sql, string allowedSqlState, CancellationToken cancellationToken)
    {
        var session = _session.Value;
        if (session is null)
        {
            try
            {
                await RunAsync(sql, cancellationToken);
                return true;
            }
            catch (PostgresException e) when (e.SqlState == allowedSqlState)
            {
                return false;
            }
        }

        await session.Transaction.SaveAsync(AttemptSavepoint, cancellationToken);
        var logged = session.Statements.Count;
        try
        {
            await RunAsync(sql, cancellationToken);
            await session.Transaction.ReleaseAsync(AttemptSavepoint, cancellationToken);
            return true;
        }
        catch (PostgresException e) when (e.SqlState == allowedSqlState)
        {
            await session.Transaction.RollbackAsync(AttemptSavepoint, cancellationToken);

            // The attempt did not happen as far as the batch is concerned, so it is not listed.
            session.Statements.RemoveRange(logged, session.Statements.Count - logged);
            return false;
        }
    }

    private async Task<IReadOnlyList<SqlColumn>> GetQueryColumnsAsync(
        string sql, CancellationToken cancellationToken)
    {
        // Asking for the result's shape only: the statement is planned but returns no rows.
        var probe = $"SELECT * FROM (\n{sql.Trim().TrimEnd(';')}\n) AS abcdb_query LIMIT 0";
        var session = _session.Value;
        await using var connection = session is null
            ? await _dataSource.OpenConnectionAsync(cancellationToken)
            : null;

        try
        {
            await using var command = new NpgsqlCommand(
                probe, session?.Connection ?? connection, session?.Transaction);
            await using var reader = await command.ExecuteReaderAsync(CommandBehavior.SchemaOnly, cancellationToken);

            var columns = new List<SqlColumn>();
            for (var i = 0; i < reader.FieldCount; i++)
            {
                var name = reader.GetName(i);
                columns.Add(new SqlColumn
                {
                    Name = new SqlColumnName(name),
                    DataKind = DataKindOf(reader.GetPostgresType(i).InternalName, $"Query column '{name}'"),
                    IsNullable = true,
                });
            }

            return columns;
        }
        catch (PostgresException e)
        {
            throw new InvalidOperationException($"The query is not valid: {e.MessageText}", e);
        }
    }
}
