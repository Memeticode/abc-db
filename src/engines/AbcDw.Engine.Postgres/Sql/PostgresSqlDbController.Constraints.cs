using static AbcDw.Engine.Postgres.PostgresSql;

namespace AbcDw.Engine.Postgres;

// Adding indexes and foreign keys to an existing table, dropping them, and finding the
// foreign keys that refer to a table.
public sealed partial class PostgresSqlDbController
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
        await RunAsync(CreateIndexSql(command.Table, command.Index), cancellationToken);
    }

    private async Task DropIndexAsync(DropIndexCommand command, CancellationToken cancellationToken)
    {
        // In PostgreSQL an index is named within its schema, not within its table.
        var index = Quote(new SqlObjectName(command.Table.Schema, command.Index));
        if (await IndexExistsAsync(command.Table, command.Index, cancellationToken))
        {
            await RunAsync($"DROP INDEX {index}", cancellationToken);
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

        await RunAsync(
            $"ALTER TABLE {Quote(command.Table)} ADD {ForeignKeySql(command.ForeignKey)}", cancellationToken);
    }

    private async Task DropForeignKeyAsync(DropForeignKeyCommand command, CancellationToken cancellationToken)
    {
        var statement = $"ALTER TABLE {Quote(command.Table)} DROP CONSTRAINT {Quote(command.ForeignKey)}";
        if (await ForeignKeyExistsAsync(command.Table, command.ForeignKey, cancellationToken))
        {
            await RunAsync(statement, cancellationToken);
        }
    }

    /// <summary>Whether the table has an index of that name, of any kind.</summary>
    private async Task<bool> IndexExistsAsync(SqlObjectName table, string index, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            """
            SELECT 1
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class ic ON ic.oid = i.indexrelid
            WHERE n.nspname = @schema AND t.relname = @name AND ic.relname = @index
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
            FROM pg_constraint con
            JOIN pg_class t ON t.oid = con.conrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            WHERE n.nspname = @schema AND t.relname = @name AND con.contype = 'f' AND con.conname = @foreign_key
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
            SELECT DISTINCT n.nspname::text, t.relname::text
            FROM pg_constraint con
            JOIN pg_class t ON t.oid = con.conrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class rt ON rt.oid = con.confrelid
            JOIN pg_namespace rn ON rn.oid = rt.relnamespace
            WHERE rn.nspname = @schema AND rt.relname = @name AND con.contype = 'f'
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
