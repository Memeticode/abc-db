using Microsoft.Data.SqlClient;
using static AbcDb.Engine.SqlServer.SqlServerSql;

namespace AbcDb.Engine.SqlServer;

// Running several commands as one unit, previewing them, and describing queries.
public sealed partial class SqlServerSqlDbController
{
    private const string AttemptSavepoint = "abcdb_attempt";

    /// <summary>
    /// The connection and transaction a batch runs on, and the SQL statements it has run so far.
    /// </summary>
    private sealed class Session(SqlConnection connection, SqlTransaction transaction)
    {
        public SqlConnection Connection { get; } = connection;
        public SqlTransaction Transaction { get; } = transaction;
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
        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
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
                    // SQL Server already rolled the transaction back itself after a severe error.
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
    /// <returns>False when the statement failed with that error; any other failure is thrown.</returns>
    /// <remarks>
    /// Inside a batch the attempt is wrapped in a savepoint, so a failed attempt leaves nothing behind.
    /// </remarks>
    private async Task<bool> TryRunAsync(string sql, int allowedErrorNumber, CancellationToken cancellationToken)
    {
        var session = _session.Value;
        if (session is null)
        {
            try
            {
                await RunAsync(sql, cancellationToken);
                return true;
            }
            catch (SqlException e) when (e.Number == allowedErrorNumber)
            {
                return false;
            }
        }

        session.Transaction.Save(AttemptSavepoint);
        var logged = session.Statements.Count;
        try
        {
            await RunAsync(sql, cancellationToken);
            return true;
        }
        catch (SqlException e) when (e.Number == allowedErrorNumber)
        {
            session.Transaction.Rollback(AttemptSavepoint);

            // The attempt did not happen as far as the batch is concerned, so it is not listed.
            session.Statements.RemoveRange(logged, session.Statements.Count - logged);
            return false;
        }
    }

    private async Task<IReadOnlyList<SqlColumn>> GetQueryColumnsAsync(
        string sql, CancellationToken cancellationToken)
    {
        // SQL Server describes a statement's result without running it. A statement that is
        // not valid comes back as one row carrying the error.
        var described = await ReadAsync(
            """
            SELECT name, system_type_name, is_nullable, error_message
            FROM sys.dm_exec_describe_first_result_set(@sql, NULL, 0)
            WHERE is_hidden = 0 OR error_message IS NOT NULL
            ORDER BY column_ordinal
            """,
            reader => (
                Name: reader.IsDBNull(0) ? null : reader.GetString(0),
                Type: reader.IsDBNull(1) ? null : reader.GetString(1),
                IsNullable: reader.IsDBNull(2) || reader.GetBoolean(2),
                Error: reader.IsDBNull(3) ? null : reader.GetString(3)),
            cancellationToken,
            ("sql", sql.Trim().TrimEnd(';')));

        var columns = new List<SqlColumn>();
        foreach (var column in described)
        {
            if (column.Error is not null)
            {
                throw new InvalidOperationException($"The query is not valid: {column.Error}");
            }

            if (string.IsNullOrEmpty(column.Name) || column.Type is null)
            {
                throw new InvalidOperationException(
                    "The query is not valid: every column needs a name. Give computed columns an alias.");
            }

            // The type arrives with its size, such as decimal(38,10) or nvarchar(max).
            var baseType = column.Type.Split('(')[0];
            columns.Add(new SqlColumn
            {
                Name = new SqlColumnName(column.Name),
                DataKind = DataKindOf(baseType, $"Query column '{column.Name}'"),
                IsNullable = column.IsNullable,
            });
        }

        if (columns.Count == 0)
        {
            throw new InvalidOperationException("The query is not valid: it returns no columns.");
        }

        return columns;
    }
}
