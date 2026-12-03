using Xunit;

namespace AbcDb.Engine.ContractTests;

/// <summary>Adding and dropping table columns with <see cref="AlterTableCommand"/>.</summary>
public abstract class AlterTableContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    /// <summary>Creates an orders table holding two rows.</summary>
    private async Task<SqlObjectName> CreateOrdersAsync()
    {
        var name = new SqlObjectName("warehouse", Unique("orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(name)));
        await Engine.InsertRowsAsync(
            name,
            ["order_id", "customer", "amount", "ordered_on"],
            [1L, "Ada", 10.50m, new DateOnly(2026, 1, 5)],
            [2L, "Grace", 20.00m, new DateOnly(2026, 1, 6)]);
        return name;
    }

    private async Task<SqlTable> TableAsync(SqlObjectName name) =>
        await Controller.QueryAsync(new GetTableQuery(name)) ?? throw new InvalidOperationException("No table.");

    [Fact]
    public async Task AddedColumnsGoLastAndHoldNullInExistingRows()
    {
        var orders = await CreateOrdersAsync();

        await Controller.ExecuteAsync(new AlterTableCommand(orders)
        {
            AddColumns =
            [
                new SqlColumn { Name = new("region"), DataKind = SqlDataKind.String },
                // Asking for NOT NULL is ignored: existing rows have no value for a new column.
                new SqlColumn { Name = new("is_paid"), DataKind = SqlDataKind.Boolean, IsNullable = false },
            ],
        });

        var table = await TableAsync(orders);
        Assert.Equal(
            new[] { "order_id", "customer", "amount", "ordered_on", "region", "is_paid" },
            ColumnNames(table.Columns));
        Assert.Equal(SqlDataKind.String, table.Columns[4].DataKind);
        Assert.Equal(SqlDataKind.Boolean, table.Columns[5].DataKind);
        Assert.True(table.Columns[5].IsNullable);
        Assert.Equal(
            new object?[][] { new object?[] { 1L, "Ada", null, null }, new object?[] { 2L, "Grace", null, null } },
            await RowsAsync(orders, "order_id", "customer", "region", "is_paid"));
    }

    [Fact]
    public async Task DroppedColumnsDisappearAndTheRestOfTheDataIsKept()
    {
        var orders = await CreateOrdersAsync();

        await Controller.ExecuteAsync(new AlterTableCommand(orders)
        {
            DropColumns = [new("customer"), new("ordered_on")],
        });

        var table = await TableAsync(orders);
        Assert.Equal(new[] { "order_id", "amount" }, ColumnNames(table.Columns));
        Assert.Equal(new[] { new SqlColumnName("order_id") }, table.KeyColumns);
        Assert.Equal(
            new object?[][] { new object?[] { 1L, 10.50m }, new object?[] { 2L, 20.00m } },
            await RowsAsync(orders, "order_id", "amount"));
    }

    [Fact]
    public async Task ColumnsCanBeAddedAndDroppedInOneCommand()
    {
        var orders = await CreateOrdersAsync();

        await Controller.ExecuteAsync(new AlterTableCommand(orders)
        {
            AddColumns = [new SqlColumn { Name = new("region"), DataKind = SqlDataKind.String }],
            DropColumns = [new("customer")],
        });

        Assert.Equal(
            new[] { "order_id", "amount", "ordered_on", "region" },
            ColumnNames((await TableAsync(orders)).Columns));
    }

    [Fact]
    public async Task CommandWithNoChangesDoesNothing()
    {
        var orders = await CreateOrdersAsync();

        await Controller.ExecuteAsync(new AlterTableCommand(orders));

        Assert.Equal(
            new[] { "order_id", "customer", "amount", "ordered_on" },
            ColumnNames((await TableAsync(orders)).Columns));
    }

    [Fact]
    public async Task TableIsBroughtInLineWithAViewThatGainedAndLostColumns()
    {
        var staging = await CreateOrdersAsync();
        var view = new SqlObjectName("transform", Unique("v_input"));
        var output = new SqlObjectName("warehouse", Unique("output"));

        // The output table starts out matching the first version of the view.
        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition = $"SELECT order_id, customer, amount FROM {staging.Schema}.{staging.Name}",
        }));
        var firstVersion = await Controller.QueryAsync(new GetViewQuery(view));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = output,
            Columns = firstVersion!.Columns,
            KeyColumns = [new("order_id")],
        }));
        await Engine.InsertRowsAsync(output, ["order_id", "customer", "amount"], [1L, "Ada", 10.50m]);

        // The engineer edits the view: customer goes, ordered_on and a computed column arrive.
        await Controller.ExecuteAsync(new CreateOrReplaceViewCommand(new SqlView
        {
            Name = view,
            Definition =
                "SELECT order_id, amount, ordered_on, amount * 2 AS doubled " +
                $"FROM {staging.Schema}.{staging.Name}",
        }));

        var desired = (await Controller.QueryAsync(new GetViewQuery(view)))!.Columns;
        var diff = SqlColumnDiff.Between((await TableAsync(output)).Columns, desired);
        Assert.Equal(new[] { "ordered_on", "doubled" }, ColumnNames(diff.Added));
        Assert.Equal(new[] { "customer" }, ColumnNames(diff.Removed));
        Assert.Empty(diff.Changed);

        await Controller.ExecuteAsync(new AlterTableCommand(output)
        {
            AddColumns = diff.Added,
            DropColumns = diff.Removed.Select(column => column.Name).ToArray(),
        });

        var table = await TableAsync(output);
        Assert.True(SqlColumnDiff.Between(table.Columns, desired).IsEmpty);
        Assert.Equal(new[] { "order_id", "amount", "ordered_on", "doubled" }, ColumnNames(table.Columns));
        Assert.Equal(
            new object?[][] { new object?[] { 1L, 10.50m, null, null } },
            await RowsAsync(output, "order_id", "amount", "ordered_on", "doubled"));
    }

    // Rejected changes

    [Fact]
    public async Task MissingTableIsRejected()
    {
        var missing = new SqlObjectName("warehouse", Unique("missing"));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(missing) { DropColumns = [new("customer")] }));
    }

    [Fact]
    public async Task AddingAColumnThatExistsIsRejected()
    {
        var orders = await CreateOrdersAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(orders)
            {
                AddColumns = [new SqlColumn { Name = new("customer"), DataKind = SqlDataKind.String }],
            }));
    }

    [Fact]
    public async Task DroppingAColumnThatDoesNotExistIsRejected()
    {
        var orders = await CreateOrdersAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(orders) { DropColumns = [new("region")] }));
    }

    [Fact]
    public async Task DroppingAKeyColumnIsRejected()
    {
        var orders = await CreateOrdersAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(orders) { DropColumns = [new("order_id")] }));
        Assert.Equal(new[] { new SqlColumnName("order_id") }, (await TableAsync(orders)).KeyColumns);
    }

    [Fact]
    public async Task RejectedCommandChangesNothing()
    {
        var orders = await CreateOrdersAsync();

        // The add is valid, but the drop names a missing column, so neither is applied.
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(orders)
            {
                AddColumns = [new SqlColumn { Name = new("region"), DataKind = SqlDataKind.String }],
                DropColumns = [new("no_such_column")],
            }));

        Assert.Equal(
            new[] { "order_id", "customer", "amount", "ordered_on" },
            ColumnNames((await TableAsync(orders)).Columns));
    }
}
