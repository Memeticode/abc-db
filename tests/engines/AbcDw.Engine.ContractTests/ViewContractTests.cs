using Xunit;

namespace AbcDw.Engine.ContractTests;

public abstract class ViewContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    [Fact]
    public async Task CreatedViewReadsBackWithColumnsFromTheDatabase()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var view = new SqlObjectName("transform", Unique("v_orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));

        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition = $"SELECT order_id, amount FROM {table.Schema}.{table.Name}",
        }));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(view, SqlObjectKind.View)));

        var actual = await Controller.QueryAsync(new GetViewQuery(view));
        Assert.NotNull(actual);
        Assert.Equal(new[] { "order_id", "amount" }, ColumnNames(actual.Columns));
        Assert.Equal(new[] { SqlDataKind.Int64, SqlDataKind.Decimal }, DataKinds(actual.Columns));
    }

    [Fact]
    public async Task MissingViewReadsBackAsNull()
    {
        var view = new SqlObjectName("transform", Unique("missing"));

        Assert.Null(await Controller.QueryAsync(new GetViewQuery(view)));
    }

    [Fact]
    public async Task ReplacingAViewChangesItsColumns()
    {
        var table = new SqlObjectName("warehouse", Unique("orders"));
        var view = new SqlObjectName("transform", Unique("v_orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));
        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition = $"SELECT order_id FROM {table.Schema}.{table.Name}",
        }));

        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition = $"SELECT customer, ordered_on FROM {table.Schema}.{table.Name}",
        }));

        var actual = await Controller.QueryAsync(new GetViewQuery(view));
        Assert.NotNull(actual);
        Assert.Equal(new[] { "customer", "ordered_on" }, ColumnNames(actual.Columns));
    }

    [Fact]
    public async Task ViewDependenciesListTheTablesItReads()
    {
        var orders = new SqlObjectName("warehouse", Unique("orders"));
        var returns = new SqlObjectName("warehouse", Unique("returns"));
        var view = new SqlObjectName("transform", Unique("v_net_orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(orders)));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(returns)));
        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition =
                $"SELECT o.order_id FROM {orders.Schema}.{orders.Name} o " +
                $"LEFT JOIN {returns.Schema}.{returns.Name} r ON r.order_id = o.order_id " +
                "WHERE r.order_id IS NULL",
        }));

        var dependencies = await Controller.QueryAsync(new GetViewDependenciesQuery(view));

        Assert.Equal(
            new[] { orders, returns }.OrderBy(name => name.Name),
            dependencies.OrderBy(name => name.Name));
    }
}
