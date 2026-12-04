namespace AbcDw.Engine.SqlServer;

// Dropping objects and checking that they exist.
public sealed partial class SqlServerSqlDbController
{
    private static readonly string[] TableTypes = ["U"];
    private static readonly string[] ViewTypes = ["V"];
    private static readonly string[] ProcedureTypes = ["P"];
    private static readonly string[] FunctionTypes = ["FN", "IF", "TF"];
    private static readonly string[] TableFunctionTypes = ["IF", "TF"];

    private static readonly string[] TriggerTypes = ["TR"];

    private static string[] TypesOf(SqlObjectKind kind) => kind switch
    {
        SqlObjectKind.Table => TableTypes,
        SqlObjectKind.View => ViewTypes,
        SqlObjectKind.Procedure => ProcedureTypes,
        SqlObjectKind.Function => FunctionTypes,
        SqlObjectKind.Trigger => TriggerTypes,
        _ => throw new NotSupportedException($"The SQL Server engine does not support object kind '{kind}'."),
    };

    protected override Task DropObjectAsync(SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken) =>
        RunAsync($"DROP {KindKeyword(kind)} IF EXISTS {Quote(name)}", cancellationToken);

    protected override Task<List<SqlObjectName>> GetTableNamesAsync(string schema, CancellationToken cancellationToken) =>
        ReadAsync(
            """
            SELECT s.name, t.name
            FROM sys.tables t
            JOIN sys.schemas s ON s.schema_id = t.schema_id
            WHERE s.name = @schema AND t.is_ms_shipped = 0
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", schema));

    protected override Task<bool> ObjectExistsAsync(
        SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken) =>
        ObjectExistsAsync(name, TypesOf(kind), cancellationToken);

    private async Task<bool> ObjectExistsAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            $"""
            SELECT 1
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type IN ({InTypes(types)})
            """,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
        return rows.Count > 0;
    }
}
