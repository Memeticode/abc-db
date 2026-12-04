using System.Data.Common;

namespace AbcDw;

/// <summary>
/// The part of an <see cref="ISqlDbController"/> that is the same for every database engine:
/// which code handles which operation, the rules an operation must follow, the checks made
/// before anything is changed, and running several commands as one unit.
/// </summary>
/// <remarks>
/// An engine derives from this class and supplies what differs between engines: how to
/// connect, the SQL text of each statement, and how to read the system catalog. So the engines
/// accept and reject the same operations by construction. The parts of this class are grouped
/// by subject in the folders next to this file.
/// </remarks>
public abstract partial class SqlDbController : ISqlDbController
{
    /// <summary>The engine's name as it appears in messages, for example <c>PostgreSQL</c>.</summary>
    protected abstract string EngineName { get; }

    public Task ExecuteAsync(ISqlCommand command, CancellationToken cancellationToken = default) => command switch
    {
        null => throw new ArgumentNullException(nameof(command)),
        CreateSchemaCommand c => RunAsync(CreateSchemaSql(c.Schema), cancellationToken),
        CreateTableCommand c => CreateTableAsync(c.Table, cancellationToken),
        AlterTableCommand c => AlterTableAsync(c, cancellationToken),
        InsertRowsCommand c => InsertRowsAsync(c, cancellationToken),
        UpsertRowsCommand c => UpsertRowsAsync(c, cancellationToken),
        UpdateRowsCommand c => UpdateRowsAsync(c, cancellationToken),
        DeleteRowsCommand c => DeleteRowsAsync(c, cancellationToken),
        CreateIndexCommand c => CreateIndexAsync(c, cancellationToken),
        DropIndexCommand c => DropIndexAsync(c, cancellationToken),
        CreateForeignKeyCommand c => CreateForeignKeyAsync(c, cancellationToken),
        DropForeignKeyCommand c => DropForeignKeyAsync(c, cancellationToken),
        BatchCommand c => ExecuteBatchAsync(c, cancellationToken),
        CreateOrReplaceViewCommand c => CreateOrReplaceViewAsync(c.View, cancellationToken),
        CreateOrReplaceProcedureCommand c => CreateOrReplaceProcedureAsync(c.Procedure, cancellationToken),
        CreateOrReplaceFunctionCommand c => CreateOrReplaceFunctionAsync(c.Function, cancellationToken),
        CreateOrReplaceTriggerCommand c => CreateOrReplaceTriggerAsync(c.Trigger, cancellationToken),
        DropObjectCommand c => DropObjectAsync(c.Name, c.Kind, cancellationToken),
        ExecuteProcedureCommand c => RunAsync(ExecuteProcedureSql(c.Procedure), cancellationToken),
        _ => throw new NotSupportedException(
            $"The {EngineName} engine does not support the command '{command.GetType().Name}'."),
    };

    public async Task<TResult> QueryAsync<TResult>(
        ISqlQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        object? result = query switch
        {
            null => throw new ArgumentNullException(nameof(query)),
            SchemaExistsQuery q => await SchemaExistsAsync(q.Schema, cancellationToken),
            ObjectExistsQuery q => await ObjectExistsAsync(q.Name, q.Kind, cancellationToken),
            GetTableQuery q => await GetTableAsync(q.Name, cancellationToken),
            GetIndexQuery q => (await GetIndexesAsync(q.Table, cancellationToken))
                .FirstOrDefault(index => index.Name == q.Index),
            GetForeignKeyQuery q => (await GetForeignKeysAsync(q.Table, cancellationToken))
                .FirstOrDefault(foreignKey => foreignKey.Name == q.ForeignKey),
            GetReferencingForeignKeysQuery q => await GetReferencingForeignKeysAsync(q.Table, cancellationToken),
            GetViewQuery q => await GetViewAsync(q.Name, cancellationToken),
            GetProcedureQuery q => await GetProcedureAsync(q.Name, cancellationToken),
            GetFunctionQuery q => await GetFunctionAsync(q.Name, cancellationToken),
            GetTriggerQuery q => await GetTriggerAsync(q.Name, cancellationToken),
            GetViewDependenciesQuery q => await GetViewDependenciesAsync(q.View, cancellationToken),
            GetRowsQuery q => await GetRowsAsync(q, cancellationToken),
            GetQueryColumnsQuery q => await GetQueryColumnsAsync(q.Sql, cancellationToken),
            PreviewBatchQuery q => (await RunBatchAsync(q.Commands, commit: false, cancellationToken)).Preview,
            _ => throw new NotSupportedException(
                $"The {EngineName} engine does not support the query '{query.GetType().Name}'."),
        };

        return (TResult)result!;
    }

    // Names

    /// <summary>Returns the identifier quoted for use in SQL, after checking that it is safe to use.</summary>
    /// <exception cref="ArgumentException">
    /// The identifier is missing, has unsafe characters, or is longer than the engine allows.
    /// </exception>
    protected abstract string Quote(string identifier);

    protected string Quote(SqlObjectName name) => $"{Quote(name.Schema)}.{Quote(name.Name)}";

    protected string Quote(SqlColumnName name) => Quote(name.Name);

    /// <summary>The name as it appears in messages.</summary>
    protected static string Label(SqlObjectName name) => $"{name.Schema}.{name.Name}";

    // Database access

    /// <summary>Opens a new connection to the database. The caller disposes it.</summary>
    protected abstract Task<DbConnection> OpenConnectionAsync(CancellationToken cancellationToken);

    /// <summary>A value waiting to be attached to a command as a typed parameter.</summary>
    /// <param name="Name">The parameter's name, without a prefix.</param>
    /// <param name="Kind">The kind of value the parameter holds, which decides its database type.</param>
    /// <param name="Value">The value, or <see cref="DBNull.Value"/> for null.</param>
    protected sealed record SqlParameterValue(string Name, SqlDataKind Kind, object Value);

    /// <summary>Creates a parameter of the database type the engine uses for the kind of value.</summary>
    protected abstract DbParameter CreateParameter(SqlParameterValue value);

    protected void AddParameters(DbCommand command, IEnumerable<SqlParameterValue> values)
    {
        foreach (var value in values)
        {
            command.Parameters.Add(CreateParameter(value));
        }
    }

    /// <summary>Creates a command on a connection. The caller disposes it.</summary>
    protected static DbCommand CreateCommand(DbConnection connection, DbTransaction? transaction, string sql)
    {
        var command = connection.CreateCommand();
        command.CommandText = sql;
        command.Transaction = transaction;
        return command;
    }

    /// <summary>Runs one statement, as part of the current batch when there is one.</summary>
    protected async Task RunAsync(string sql, CancellationToken cancellationToken)
    {
        if (_session.Value is { } session)
        {
            session.Statements.Add(sql);
            await using var batched = CreateCommand(session.Connection, session.Transaction, sql);
            await batched.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var command = CreateCommand(connection, null, sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    /// <summary>
    /// Runs several statements so that either all of them are applied or none is, as part of
    /// the current batch when there is one.
    /// </summary>
    protected async Task RunInTransactionAsync(IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        if (_session.Value is not null)
        {
            // A batch already runs in a transaction.
            foreach (var sql in statements)
            {
                await RunAsync(sql, cancellationToken);
            }

            return;
        }

        await using var connection = await OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var sql in statements)
        {
            await using var command = CreateCommand(connection, transaction, sql);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Reads rows from the system catalog and maps each to a value.</summary>
    /// <param name="sql">The statement to run. It refers to a parameter as <c>@name</c>.</param>
    /// <param name="map">Turns the current row of the reader into a value.</param>
    /// <param name="cancellationToken">Cancels the read.</param>
    /// <param name="parameters">The statement's parameters, by name without the prefix.</param>
    protected async Task<List<T>> ReadAsync<T>(
        string sql,
        Func<DbDataReader, T> map,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        // Inside a batch, reads use the batch's transaction so they see its uncommitted changes.
        var session = _session.Value;
        await using var connection = session is null ? await OpenConnectionAsync(cancellationToken) : null;
        await using var command = CreateCommand(session?.Connection ?? connection!, session?.Transaction, sql);
        foreach (var (name, value) in parameters)
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = $"@{name}";
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }
}
