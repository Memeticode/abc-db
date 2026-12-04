namespace AbcDw.Engine.SqlServer;

// Schemas.
public sealed partial class SqlServerSqlDbController
{
    // CREATE SCHEMA must be the only statement in its batch, so it runs through EXEC.
    protected override string CreateSchemaSql(string schema) =>
        $"IF SCHEMA_ID(N'{Unquoted(schema)}') IS NULL EXEC(N'CREATE SCHEMA {Quote(schema)}')";

    protected override async Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            "SELECT 1 FROM sys.schemas WHERE name = @schema",
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", schema));
        return rows.Count > 0;
    }
}
