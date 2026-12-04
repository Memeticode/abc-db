using Xunit;

namespace AbcDw.Engine.ContractTests;

/// <summary>Procedures and functions.</summary>
public abstract class RoutineContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    // Procedures

    [Fact]
    public async Task UserWrittenProcedureRunsItsBody()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var procedure = new SqlObjectName("transform", Unique("up_seed"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));

        await Controller.ExecuteAsync(new CreateOrReplaceProcedureCommand(new SqlProcedure
        {
            Name = procedure,
            Definition = $"INSERT INTO {table.Schema}.{table.Name} (order_id, customer) VALUES (1, 'Ada');",
        }));
        await Controller.ExecuteAsync(new ExecuteProcedureCommand(procedure));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(procedure, SqlObjectKind.Procedure)));
        Assert.Equal(
            new object?[][] { new object?[] { 1L, "Ada" } },
            await RowsAsync(table, "order_id", "customer"));
    }

    [Fact]
    public async Task UserWrittenProcedureReadsBackWithItsBody()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var procedure = new SqlObjectName("transform", Unique("up_seed"));
        var body = $"INSERT INTO {table.Schema}.{table.Name} (order_id) VALUES (1);";
        await Controller.ExecuteAsync(new CreateOrReplaceProcedureCommand(new SqlProcedure
        {
            Name = procedure,
            Definition = body,
        }));

        var actual = await Controller.QueryAsync(new GetProcedureQuery(procedure));

        Assert.NotNull(actual);
        Assert.Equal(procedure, actual.Name);
        Assert.Empty(actual.Parameters);
        Assert.Equal(body, actual.Definition);
    }

    [Fact]
    public async Task GeneratedCreateTableProcedureCreatesTheTableWhenRun()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var procedure = new SqlObjectName("transform", Unique("up_create"));

        await Controller.ExecuteAsync(new GenerateCreateTableProcedureCommand(procedure, OrdersTable(table)));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(table, SqlObjectKind.Table)));

        await Controller.ExecuteAsync(new ExecuteProcedureCommand(procedure));

        var actual = await Controller.QueryAsync(new GetTableQuery(table));
        Assert.NotNull(actual);
        Assert.Equal(new[] { "order_id", "customer", "amount", "ordered_on" }, ColumnNames(actual.Columns));
        Assert.Equal(new[] { new SqlColumnName("order_id") }, actual.KeyColumns);
    }

    [Fact]
    public async Task GeneratedDropTableProcedureDropsTheTableWhenRun()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var procedure = new SqlObjectName("transform", Unique("up_delete"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));

        await Controller.ExecuteAsync(new GenerateDropTableProcedureCommand(procedure, table));
        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(table, SqlObjectKind.Table)));

        await Controller.ExecuteAsync(new ExecuteProcedureCommand(procedure));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(table, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task MissingProcedureAndFunctionReadBackAsNull()
    {
        var name = new SqlObjectName("transform", Unique("missing"));

        Assert.Null(await Controller.QueryAsync(new GetProcedureQuery(name)));
        Assert.Null(await Controller.QueryAsync(new GetFunctionQuery(name)));
    }

    // Functions

    [Fact]
    public async Task FunctionReturningRowsReadsBackWithItsParametersAndColumns()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var function = new SqlObjectName("warehouse", Unique("fn_large_orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));
        await Engine.InsertRowsAsync(
            table,
            ["order_id", "amount"],
            [1L, 5m],
            [2L, 50m]);

        await Controller.ExecuteAsync(new CreateOrReplaceFunctionCommand(new SqlFunction
        {
            Name = function,
            Parameters = [new SqlRoutineParameter { Name = "minimum", DataKind = SqlDataKind.Decimal }],
            ReturnColumns =
            [
                new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64 },
                new SqlColumn { Name = new("amount"), DataKind = SqlDataKind.Decimal },
            ],
            Definition =
                $"SELECT o.order_id, o.amount FROM {table.Schema}.{table.Name} o " +
                $"WHERE o.amount >= {Engine.ParameterReference("minimum")}",
        }));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(function, SqlObjectKind.Function)));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(function, SqlObjectKind.Procedure)));

        var actual = await Controller.QueryAsync(new GetFunctionQuery(function));
        Assert.NotNull(actual);
        Assert.Equal(new[] { "minimum" }, actual.Parameters.Select(parameter => parameter.Name).ToArray());
        Assert.Equal(
            new[] { SqlDataKind.Decimal },
            actual.Parameters.Select(parameter => parameter.DataKind).ToArray());
        Assert.Equal(new[] { "order_id", "amount" }, ColumnNames(actual.ReturnColumns));
        Assert.Null(actual.ReturnKind);

        // Call the function through a view, which is the engine-neutral way to read its rows.
        var view = new SqlObjectName("transform", Unique("v_large_orders"));
        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition = $"SELECT f.order_id FROM {function.Schema}.{function.Name}(10) f",
        }));
        Assert.Equal(new object?[][] { new object?[] { 2L } }, await RowsAsync(view, "order_id"));
    }

    [Fact]
    public async Task ReplacingAFunctionCanChangeItsReturnType()
    {
        var function = new SqlObjectName("warehouse", Unique("fn_answer"));
        await Controller.ExecuteAsync(new CreateOrReplaceFunctionCommand(new SqlFunction
        {
            Name = function,
            ReturnKind = SqlDataKind.Int64,
            Definition = "SELECT CAST(42 AS bigint)",
        }));

        await Controller.ExecuteAsync(new CreateOrReplaceFunctionCommand(new SqlFunction
        {
            Name = function,
            ReturnKind = SqlDataKind.String,
            Definition = "SELECT 'forty-two'",
        }));

        var actual = await Controller.QueryAsync(new GetFunctionQuery(function));
        Assert.NotNull(actual);
        Assert.Equal(SqlDataKind.String, actual.ReturnKind);
        Assert.Empty(actual.ReturnColumns);
    }
}
