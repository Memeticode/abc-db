using static AbcDw.Engine.SqlServer.SqlServerSqlDialect;

namespace AbcDw.Engine.SqlServer;

// Tables and their columns.
public sealed partial class SqlServerSqlDbController
{
    protected override SqlDataKind DataKindOf(string typeName, string owner) =>
        SqlServerSqlDialect.DataKindOf(typeName, owner);

    // SQL Server cannot index its unbounded text and binary types, so a column that is part of
    // a key, an index's key, or a foreign key gets the largest indexable size.
    protected override string ColumnSql(SqlColumn column, bool isKey, bool isIndexed) =>
        $"{Quote(column.Name)} {TypeName(column.DataKind, isIndexed)} " +
        (column.IsGenerated ? "IDENTITY(1, 1) NOT NULL" : column.IsNullable && !isKey ? "NULL" : "NOT NULL");

    protected override IReadOnlyList<string> AlterTableSql(
        SqlObjectName table, IReadOnlyList<SqlColumn> addColumns, IReadOnlyList<SqlColumnName> dropColumns)
    {
        // SQL Server needs one statement to add columns and another to drop them.
        var name = Quote(table);
        var statements = new List<string>();
        if (addColumns.Count > 0)
        {
            var added = addColumns.Select(column => $"{Quote(column.Name)} {TypeName(column.DataKind)} NULL");
            statements.Add($"ALTER TABLE {name} ADD {string.Join(", ", added)}");
        }

        if (dropColumns.Count > 0)
        {
            statements.Add($"ALTER TABLE {name} DROP COLUMN {string.Join(", ", dropColumns.Select(Quote))}");
        }

        return statements;
    }

    protected override Task<List<SqlColumn>> GetTableColumnsAsync(
        SqlObjectName table, CancellationToken cancellationToken) =>
        GetColumnsAsync(table, TableTypes, cancellationToken);

    /// <summary>The primary key columns of a table in key order. Empty for a view or a table with no key.</summary>
    protected override Task<List<SqlColumnName>> GetKeyColumnsAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.objects o ON o.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.is_primary_key = 1 AND s.name = @schema AND o.name = @name
              AND i.object_id = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@name))
            ORDER BY ic.key_ordinal
            """,
            reader => new SqlColumnName(reader.GetString(0)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    private async Task<List<SqlColumn>> GetColumnsAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        var columns = await GetCatalogColumnsAsync(name, types, cancellationToken);
        return columns.Select(column => ToColumn(name, column)).ToList();
    }

    private Task<List<SqlCatalogColumn>> GetCatalogColumnsAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        // TYPE_NAME of the system type resolves alias types such as sysname to their base type.
        // A view's column also says it is an identity when the table column behind it is one.
        return ReadAsync(
            $"""
            SELECT c.name, TYPE_NAME(c.system_type_id), c.is_nullable,
                   CAST(CASE WHEN o.type = 'U' THEN c.is_identity ELSE 0 END AS bit)
            FROM sys.columns c
            JOIN sys.objects o ON o.object_id = c.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type IN ({InTypes(types)})
              AND c.object_id = OBJECT_ID(QUOTENAME(@schema) + N'.' + QUOTENAME(@name))
            ORDER BY c.column_id
            """,
            reader => new SqlCatalogColumn(
                reader.GetString(0), reader.GetString(1), reader.GetBoolean(2), reader.GetBoolean(3)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }
}
