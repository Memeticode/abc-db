using static AbcDw.Engine.Postgres.PostgresSqlDialect;

namespace AbcDw.Engine.Postgres;

// Tables and their columns.
public sealed partial class PostgresSqlDbController
{
    protected override SqlDataKind DataKindOf(string typeName, string owner) =>
        PostgresSqlDialect.DataKindOf(typeName, owner);

    // An identity column never allows null. ALWAYS makes PostgreSQL refuse a value given for it.
    protected override string ColumnSql(SqlColumn column, bool isKey, bool isIndexed) =>
        $"{Quote(column.Name)} {TypeName(column.DataKind)}" +
        (column.IsGenerated ? " GENERATED ALWAYS AS IDENTITY" : column.IsNullable ? "" : " NOT NULL");

    protected override IReadOnlyList<string> AlterTableSql(
        SqlObjectName table, IReadOnlyList<SqlColumn> addColumns, IReadOnlyList<SqlColumnName> dropColumns)
    {
        // PostgreSQL takes every change in one statement. An added column allows null unless told otherwise.
        var changes = addColumns
            .Select(column => $"ADD COLUMN {Quote(column.Name)} {TypeName(column.DataKind)}")
            .Concat(dropColumns.Select(column => $"DROP COLUMN {Quote(column)}"));
        return [$"ALTER TABLE {Quote(table)} {string.Join(", ", changes)}"];
    }

    protected override Task<List<SqlColumn>> GetTableColumnsAsync(
        SqlObjectName table, CancellationToken cancellationToken) =>
        GetColumnsAsync(table, TableKinds, cancellationToken);

    /// <summary>The primary key columns of a table in key order. Empty for a view or a table with no key.</summary>
    protected override Task<List<SqlColumnName>> GetKeyColumnsAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT a.attname::text
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN LATERAL unnest(i.indkey::int2[]) WITH ORDINALITY AS k (attnum, position)
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
            WHERE i.indisprimary AND n.nspname = @schema AND c.relname = @name
            ORDER BY k.position
            """,
            reader => new SqlColumnName(reader.GetString(0)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    private async Task<List<SqlColumn>> GetColumnsAsync(
        SqlObjectName name, string[] relationKinds, CancellationToken cancellationToken)
    {
        var columns = await GetCatalogColumnsAsync(name, relationKinds, cancellationToken);
        return columns.Select(column => ToColumn(name, column)).ToList();
    }

    private Task<List<SqlCatalogColumn>> GetCatalogColumnsAsync(
        SqlObjectName name, string[] relationKinds, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT a.attname::text, t.typname::text, a.attnotnull, a.attidentity::text <> ''
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_type t ON t.oid = a.atttypid
            WHERE n.nspname = @schema AND c.relname = @name AND c.relkind::text = ANY (@kinds)
              AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attnum
            """,
            reader => new SqlCatalogColumn(
                reader.GetString(0), reader.GetString(1), !reader.GetBoolean(2), reader.GetBoolean(3)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("kinds", relationKinds));
    }
}
