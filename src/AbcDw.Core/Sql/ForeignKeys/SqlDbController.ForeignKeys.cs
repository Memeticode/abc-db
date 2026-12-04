namespace AbcDw;

// Adding foreign keys to an existing table, dropping them, reading them, and finding the
// foreign keys that refer to a table.
public abstract partial class SqlDbController
{
    /// <summary>
    /// The foreign keys of a table in name order, leaving out the ones <see cref="SqlForeignKey"/>
    /// cannot describe. Empty when the table does not exist.
    /// </summary>
    protected abstract Task<List<SqlForeignKey>> GetForeignKeysAsync(
        SqlObjectName table, CancellationToken cancellationToken);

    /// <summary>Whether the table has a foreign key of that name, of any kind.</summary>
    protected abstract Task<bool> ForeignKeyExistsAsync(
        SqlObjectName table, string foreignKey, CancellationToken cancellationToken);

    /// <summary>The tables that have a foreign key, of any kind, that refers to the table.</summary>
    protected abstract Task<List<SqlObjectName>> GetReferencingTablesAsync(
        SqlObjectName table, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a new foreign key cannot take the name because a foreign key or other constraint
    /// of any table in the schema, or a table, view, procedure, or function in the schema,
    /// already has it.
    /// </summary>
    /// <remarks>
    /// Some engines keep constraint names apart per table and others per schema. Checking the
    /// whole schema on every engine makes them refuse the same names.
    /// </remarks>
    protected abstract Task<bool> ForeignKeyNameIsTakenAsync(
        string schema, string foreignKey, CancellationToken cancellationToken);

    /// <summary>Checks that the names of a table's new foreign keys are free in its schema.</summary>
    private async Task CheckForeignKeyNamesAsync(
        SqlObjectName table, IEnumerable<SqlForeignKey> foreignKeys, CancellationToken cancellationToken)
    {
        foreach (var foreignKey in foreignKeys)
        {
            if (foreignKey.Name == table.Name
                || await ForeignKeyNameIsTakenAsync(table.Schema, foreignKey.Name, cancellationToken))
            {
                throw new InvalidOperationException(
                    $"Cannot create foreign key '{foreignKey.Name}' on {Label(table)} because schema " +
                    $"'{table.Schema}' already has a constraint, table, view, procedure, or function of that name.");
            }
        }
    }

    /// <summary>The constraint clause for a foreign key, as used when creating or altering a table.</summary>
    private string ForeignKeySql(SqlForeignKey foreignKey) =>
        $"CONSTRAINT {Quote(foreignKey.Name)} FOREIGN KEY ({string.Join(", ", foreignKey.Columns.Select(Quote))}) " +
        $"REFERENCES {Quote(foreignKey.ReferencedTable)} " +
        $"({string.Join(", ", foreignKey.ReferencedColumns.Select(Quote))})" +
        (foreignKey.OnDelete is SqlForeignKeyAction.Cascade ? " ON DELETE CASCADE" : "");

    /// <summary>Checks each foreign key of a table against the table it refers to.</summary>
    private async Task CheckForeignKeysAsync(SqlTable table, CancellationToken cancellationToken)
    {
        foreach (var foreignKey in table.ForeignKeys)
        {
            var referenced = foreignKey.ReferencedTable == table.Name
                ? table
                : await GetTableAsync(foreignKey.ReferencedTable, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"Foreign key '{foreignKey.Name}' on {Label(table.Name)} refers to table " +
                        $"{Label(foreignKey.ReferencedTable)}, which does not exist.");
            SqlForeignKeyRules.CheckReference(table, foreignKey, referenced);
        }

        await SqlForeignKeyRules.CheckCascadePathsAsync(table, name => GetTableAsync(name, cancellationToken));
    }

    private async Task CreateForeignKeyAsync(CreateForeignKeyCommand command, CancellationToken cancellationToken)
    {
        var label = Label(command.Table);
        var table = await GetTableAsync(command.Table, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Cannot create foreign key '{command.ForeignKey.Name}' because table {label} does not exist.");
        await CheckForeignKeyNamesAsync(command.Table, [command.ForeignKey], cancellationToken);

        // The new foreign key is checked on its own, then the cascading routes of the table
        // are checked with its existing foreign keys included.
        var alone = new SqlTable { Name = table.Name, Columns = table.Columns, ForeignKeys = [command.ForeignKey] };
        SqlForeignKeyRules.Check(alone);
        await CheckForeignKeysAsync(alone, cancellationToken);
        await SqlForeignKeyRules.CheckCascadePathsAsync(
            new SqlTable
            {
                Name = table.Name,
                Columns = table.Columns,
                ForeignKeys = [.. table.ForeignKeys, command.ForeignKey],
            },
            name => GetTableAsync(name, cancellationToken));

        // Some engines want a foreign key column to be the same size as the column it refers
        // to, which is part of a key or a unique index.
        var statements = await IndexableColumnStatementsAsync(
            command.Table, command.ForeignKey.Columns, cancellationToken);
        statements.Add($"ALTER TABLE {Quote(command.Table)} ADD {ForeignKeySql(command.ForeignKey)}");
        await RunInTransactionAsync(statements, cancellationToken);
    }

    private async Task DropForeignKeyAsync(DropForeignKeyCommand command, CancellationToken cancellationToken)
    {
        var statement = $"ALTER TABLE {Quote(command.Table)} DROP CONSTRAINT {Quote(command.ForeignKey)}";
        if (await ForeignKeyExistsAsync(command.Table, command.ForeignKey, cancellationToken))
        {
            await RunAsync(statement, cancellationToken);
        }
    }

    private async Task<List<SqlForeignKeyReference>> GetReferencingForeignKeysAsync(
        SqlObjectName table, CancellationToken cancellationToken)
    {
        var referencing = await GetReferencingTablesAsync(table, cancellationToken);

        var references = new List<SqlForeignKeyReference>();
        foreach (var name in referencing
            .Distinct()
            .OrderBy(name => name.Schema, StringComparer.Ordinal)
            .ThenBy(name => name.Name, StringComparer.Ordinal))
        {
            var foreignKeys = await GetForeignKeysAsync(name, cancellationToken);
            references.AddRange(foreignKeys
                .Where(foreignKey => foreignKey.ReferencedTable == table)
                .Select(foreignKey => new SqlForeignKeyReference(name, foreignKey)));
        }

        return references;
    }
}
