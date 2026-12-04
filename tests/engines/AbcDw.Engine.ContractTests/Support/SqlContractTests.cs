namespace AbcDw.Engine.ContractTests;

/// <summary>Shared helpers for the contract tests.</summary>
public abstract class SqlContractTests(SqlEngineFixture engine)
{
    protected SqlEngineFixture Engine { get; } = engine;

    protected ISqlDbController Controller => Engine.Controller;

    protected static string Unique(string prefix) => SqlEngineFixture.Unique(prefix);

    /// <summary>An orders table keyed on <c>order_id</c>.</summary>
    protected static SqlTable OrdersTable(SqlObjectName name) => new()
    {
        Name = name,
        Columns =
        [
            new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64, IsNullable = false },
            new SqlColumn { Name = new("customer"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("amount"), DataKind = SqlDataKind.Decimal },
            new SqlColumn { Name = new("ordered_on"), DataKind = SqlDataKind.Date },
        ],
        KeyColumns = [new("order_id")],
    };

    protected static string[] ColumnNames(IEnumerable<SqlColumn> columns) =>
        columns.Select(column => column.Name.Name).ToArray();

    protected static SqlDataKind[] DataKinds(IEnumerable<SqlColumn> columns) =>
        columns.Select(column => column.DataKind).ToArray();

    /// <summary>Reads the named columns of every row in a table or view.</summary>
    protected async Task<object?[][]> RowsAsync(SqlObjectName source, params string[] columns)
    {
        var result = await Controller.QueryAsync(new GetRowsQuery(source, GetRowsQuery.MaxLimit)
        {
            Columns = columns.Select(column => new SqlColumnName(column)).ToArray(),
        });
        return result.Rows.Select(row => row.ToArray()).ToArray();
    }
}
