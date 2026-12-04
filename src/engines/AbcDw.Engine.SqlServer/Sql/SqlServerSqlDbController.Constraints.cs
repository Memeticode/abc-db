using static AbcDw.Engine.SqlServer.SqlServerSql;

namespace AbcDw.Engine.SqlServer;

// Adding indexes and foreign keys to an existing table, dropping them, and finding the
// foreign keys that refer to a table.
public sealed partial class SqlServerSqlDbController
{
    private async Task CreateIndexAsync(CreateIndexCommand command, CancellationToken cancellationToken)
    {
        var label = $"{command.Table.Schema}.{command.Table.Name}";
        var table = await GetTableAsync(command.Table, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Cannot create index '{command.Index.Name}' because table {label} does not exist.");
        if (await IndexExistsAsync(command.Table, command.Index.Name, cancellationToken))
        {
            throw new InvalidOperationException($"Table {label} already has an index named '{command.Index.Name}'.");
        }

        SqlIndexRules.Check(new SqlTable { Name = table.Name, Columns = table.Columns, Indexes = [command.Index] });

        var statements = await IndexableSizeStatementsAsync(
            command.Table, command.Index.KeyColumns.Select(key => key.Column), cancellationToken);
        statements.Add(CreateIndexSql(command.Table, command.Index));
        await RunInTransactionAsync(statements, cancellationToken);
    }

    private async Task DropIndexAsync(DropIndexCommand command, CancellationToken cancellationToken)
    {
        var statement = $"DROP INDEX {Quote(command.Index)} ON {Quote(command.Table)}";
        if (await IndexExistsAsync(command.Table, command.Index, cancellationToken))
        {
            await RunAsync(statement, cancellationToken);
        }
    }

    private async Task CreateForeignKeyAsync(CreateForeignKeyCommand command, CancellationToken cancellationToken)
    {
        var label = $"{command.Table.Schema}.{command.Table.Name}";
        var table = await GetTableAsync(command.Table, cancellationToken)
            ?? throw new InvalidOperationException(
                $"Cannot create foreign key '{command.ForeignKey.Name}' because table {label} does not exist.");
        if (await ForeignKeyExistsAsync(command.Table, command.ForeignKey.Name, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Table {label} already has a foreign key named '{command.ForeignKey.Name}'.");
        }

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

        // SQL Server wants a foreign key column to be the same size as the column it refers to,
        // which is part of a key or a unique index and so has an indexable size.
        var statements = await IndexableSizeStatementsAsync(command.Table, command.ForeignKey.Columns, cancellationToken);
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

    /// <summary>
    /// The statements that give the named text and binary columns an indexable size, for those
    /// that are unbounded now. A table created with the column already indexed needs none.
    /// </summary>
    private async Task<List<string>> IndexableSizeStatementsAsync(
        SqlObjectName table, IEnumerable<SqlColumnName> columns, CancellationToken cancellationToken)
    {
        // A max_length of -1 marks an unbounded column such as nvarchar(max).
        var unbounded = await ReadAsync(
            """
            SELECT c.name, TYPE_NAME(c.system_type_id), c.is_nullable
            FROM sys.columns c
            JOIN sys.objects o ON o.object_id = c.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type = 'U' AND c.max_length = -1
              AND TYPE_NAME(c.system_type_id) IN ('nvarchar', 'varchar', 'varbinary')
            """,
            reader => (Name: reader.GetString(0), Type: reader.GetString(1), IsNullable: reader.GetBoolean(2)),
            cancellationToken,
            ("schema", table.Schema),
            ("name", table.Name));

        var wanted = columns.Select(column => column.Name).ToHashSet(StringComparer.Ordinal);
        return unbounded
            .Where(column => wanted.Contains(column.Name))
            .Select(column =>
            {
                var type = column.Type switch
                {
                    "nvarchar" => TypeName(SqlDataKind.String, isKey: true),
                    "varbinary" => TypeName(SqlDataKind.Binary, isKey: true),
                    _ => "varchar(900)",
                };
                return $"ALTER TABLE {Quote(table)} ALTER COLUMN {Quote(column.Name)} {type} " +
                       (column.IsNullable ? "NULL" : "NOT NULL");
            })
            .ToList();
    }

    /// <summary>Whether the table has an index of that name, of any kind.</summary>
    private async Task<bool> IndexExistsAsync(SqlObjectName table, string index, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            """
            SELECT 1
            FROM sys.indexes i
            JOIN sys.objects o ON o.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type = 'U' AND i.name = @index
            """,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", table.Schema),
            ("name", table.Name),
            ("index", index));
        return rows.Count > 0;
    }

    /// <summary>Whether the table has a foreign key of that name, of any kind.</summary>
    private async Task<bool> ForeignKeyExistsAsync(
        SqlObjectName table, string foreignKey, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            """
            SELECT 1
            FROM sys.foreign_keys fk
            JOIN sys.objects o ON o.object_id = fk.parent_object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND fk.name = @foreign_key
            """,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", table.Schema),
            ("name", table.Name),
            ("foreign_key", foreignKey));
        return rows.Count > 0;
    }

    private async Task<List<SqlForeignKeyReference>> GetReferencingForeignKeysAsync(
        SqlObjectName table, CancellationToken cancellationToken)
    {
        var referencing = await ReadAsync(
            """
            SELECT DISTINCT s.name, o.name
            FROM sys.foreign_keys fk
            JOIN sys.objects o ON o.object_id = fk.parent_object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.objects ro ON ro.object_id = fk.referenced_object_id
            JOIN sys.schemas rs ON rs.schema_id = ro.schema_id
            WHERE rs.name = @schema AND ro.name = @name
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", table.Schema),
            ("name", table.Name));

        var references = new List<SqlForeignKeyReference>();
        foreach (var name in referencing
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
