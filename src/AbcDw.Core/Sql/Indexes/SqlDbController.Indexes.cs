namespace AbcDw;

// Adding indexes to an existing table, dropping them, and reading them.
public abstract partial class SqlDbController
{
    /// <summary>The statement that creates an index on a table.</summary>
    /// <remarks>
    /// The index must sort null as the smallest value, and a unique index must count null as a
    /// value, whatever the engine does by default.
    /// </remarks>
    protected abstract string CreateIndexSql(SqlObjectName table, SqlIndex index);

    /// <summary>The statement that drops an index of a table.</summary>
    protected abstract string DropIndexSql(SqlObjectName table, string index);

    /// <summary>
    /// The secondary indexes of a table in name order, leaving out the ones <see cref="SqlIndex"/>
    /// cannot describe. Empty when the table does not exist.
    /// </summary>
    protected abstract Task<List<SqlIndex>> GetIndexesAsync(SqlObjectName table, CancellationToken cancellationToken);

    /// <summary>Whether the table has an index of that name, of any kind.</summary>
    protected abstract Task<bool> IndexExistsAsync(
        SqlObjectName table, string index, CancellationToken cancellationToken);

    /// <summary>
    /// The statements that make existing columns ready to be part of an index's key or of a
    /// foreign key, for an engine that needs such columns to have a bounded size. By default
    /// there are none.
    /// </summary>
    protected virtual Task<List<string>> IndexableColumnStatementsAsync(
        SqlObjectName table, IReadOnlyList<SqlColumnName> columns, CancellationToken cancellationToken) =>
        Task.FromResult(new List<string>());

    private async Task CreateIndexAsync(CreateIndexCommand command, CancellationToken cancellationToken)
    {
        var label = Label(command.Table);
        var table = await GetTableAsync(command.Table, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Cannot create index '{command.Index.Name}' because table {label} does not exist.");
        if (await IndexExistsAsync(command.Table, command.Index.Name, cancellationToken))
        {
            throw new InvalidOperationException($"Table {label} already has an index named '{command.Index.Name}'.");
        }

        SqlIndexRules.Check(new SqlTable { Name = table.Name, Columns = table.Columns, Indexes = [command.Index] });

        var statements = await IndexableColumnStatementsAsync(
            command.Table, command.Index.KeyColumns.Select(key => key.Column).ToArray(), cancellationToken);
        statements.Add(CreateIndexSql(command.Table, command.Index));
        await RunInTransactionAsync(statements, cancellationToken);
    }

    private async Task DropIndexAsync(DropIndexCommand command, CancellationToken cancellationToken)
    {
        var statement = DropIndexSql(command.Table, command.Index);
        if (await IndexExistsAsync(command.Table, command.Index, cancellationToken))
        {
            await RunAsync(statement, cancellationToken);
        }
    }
}
