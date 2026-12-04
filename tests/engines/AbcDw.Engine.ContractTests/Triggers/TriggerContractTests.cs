using Xunit;

namespace AbcDw.Engine.ContractTests;

public abstract class TriggerContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    /// <summary>Creates an orders table and a log table with one <c>order_id</c> column.</summary>
    private async Task<(SqlObjectName Orders, SqlObjectName Log)> CreateOrdersAndLogAsync()
    {
        var orders = new SqlObjectName("warehouse", Unique("orders"));
        var log = new SqlObjectName("warehouse", Unique("log"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(orders)));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = log,
            Columns = [new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64 }],
        }));
        return (orders, log);
    }

    /// <summary>A trigger that copies the order IDs of the changed rows into the log table.</summary>
    /// <param name="rows">The table of changed rows to copy from: <c>inserted</c> or <c>deleted</c>.</param>
    private static SqlTrigger LogTrigger(
        SqlObjectName orders, SqlObjectName log, SqlTriggerEvents events, string rows = "inserted") => new()
    {
        Name = new SqlObjectName("warehouse", Unique("tr")),
        Table = orders,
        Events = events,
        // This statement happens to be valid on every engine.
        Definition = $"INSERT INTO {log.Schema}.{log.Name} (order_id) SELECT order_id FROM {rows};",
    };

    private async Task<long[]> LoggedAsync(SqlObjectName log) =>
        (await RowsAsync(log, "order_id")).Select(row => (long)row[0]!).Order().ToArray();

    [Fact]
    public async Task CreatedTriggerExistsAndReadsBack()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert | SqlTriggerEvents.Update);
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));
        Assert.Null(await Controller.QueryAsync(new GetTriggerQuery(trigger.Name)));

        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));
        var actual = await Controller.QueryAsync(new GetTriggerQuery(trigger.Name));
        Assert.NotNull(actual);
        Assert.Equal(trigger.Name, actual.Name);
        Assert.Equal(orders, actual.Table);
        Assert.Equal(SqlTriggerEvents.Insert | SqlTriggerEvents.Update, actual.Events);
        Assert.Equal(trigger.Definition, actual.Definition);
    }

    [Fact]
    public async Task TriggerIsNotAFunctionOrAProcedure()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert);
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Function)));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Procedure)));
        Assert.Null(await Controller.QueryAsync(new GetFunctionQuery(trigger.Name)));
    }

    [Fact]
    public async Task InsertTriggerSeesTheNewRows()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(LogTrigger(orders, log, SqlTriggerEvents.Insert)));

        await Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"], [2L, "Grace"]);
        await Engine.SetColumnAsync(orders, "customer", "Edsger");
        await Engine.DeleteRowsAsync(orders);

        Assert.Equal(new[] { 1L, 2L }, await LoggedAsync(log));
    }

    [Fact]
    public async Task UpdateTriggerSeesEveryRowOfOneStatement()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(LogTrigger(orders, log, SqlTriggerEvents.Update)));
        await Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"], [2L, "Grace"], [3L, "Alan"]);

        await Engine.SetColumnAsync(orders, "customer", "Edsger");

        Assert.Equal(new[] { 1L, 2L, 3L }, await LoggedAsync(log));
    }

    [Fact]
    public async Task DeleteTriggerSeesTheRemovedRows()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        await Controller.ExecuteAsync(
            new CreateOrReplaceTriggerCommand(LogTrigger(orders, log, SqlTriggerEvents.Delete, rows: "deleted")));
        await Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"], [2L, "Grace"]);

        await Engine.DeleteRowsAsync(orders);

        Assert.Equal(new[] { 1L, 2L }, await LoggedAsync(log));
        Assert.Empty(await RowsAsync(orders, "order_id"));
    }

    [Fact]
    public async Task FailingTriggerUndoesTheChangeThatRanIt()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(LogTrigger(orders, log, SqlTriggerEvents.Insert)));
        await Controller.ExecuteAsync(new DropObjectCommand(log, SqlObjectKind.Table));

        await Assert.ThrowsAnyAsync<System.Data.Common.DbException>(
            () => Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"]));

        Assert.Empty(await RowsAsync(orders, "order_id"));
    }

    [Fact]
    public async Task ReplacingATriggerChangesItsEventsAndDefinition()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert | SqlTriggerEvents.Update);
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));
        var replacement = new SqlTrigger
        {
            Name = trigger.Name,
            Table = orders,
            Events = SqlTriggerEvents.Delete,
            Definition = $"INSERT INTO {log.Schema}.{log.Name} (order_id) SELECT order_id + 100 FROM deleted;",
        };

        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(replacement));
        await Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"]);
        await Engine.SetColumnAsync(orders, "customer", "Edsger");
        await Engine.DeleteRowsAsync(orders);

        Assert.Equal(new[] { 101L }, await LoggedAsync(log));
        var actual = await Controller.QueryAsync(new GetTriggerQuery(trigger.Name));
        Assert.NotNull(actual);
        Assert.Equal(SqlTriggerEvents.Delete, actual.Events);
        Assert.Equal(replacement.Definition, actual.Definition);
    }

    [Fact]
    public async Task DroppedTriggerNoLongerRunsAndDroppingAgainDoesNothing()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.All);
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));

        await Controller.ExecuteAsync(new DropObjectCommand(trigger.Name, SqlObjectKind.Trigger));
        await Controller.ExecuteAsync(new DropObjectCommand(trigger.Name, SqlObjectKind.Trigger));
        await Engine.InsertRowsAsync(orders, ["order_id", "customer"], [1L, "Ada"]);

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));
        Assert.Null(await Controller.QueryAsync(new GetTriggerQuery(trigger.Name)));
        Assert.Empty(await LoggedAsync(log));
        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(orders, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task DroppingTheTableDropsItsTriggersAndTheNamesCanBeUsedAgain()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert);
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));

        await Controller.ExecuteAsync(new DropObjectCommand(orders, SqlObjectKind.Table));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));

        // The same trigger name now goes on another table.
        var (others, _) = await CreateOrdersAndLogAsync();
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(new SqlTrigger
        {
            Name = trigger.Name,
            Table = others,
            Events = SqlTriggerEvents.Insert,
            Definition = trigger.Definition,
        }));
        await Engine.InsertRowsAsync(others, ["order_id", "customer"], [7L, "Ada"]);

        Assert.Equal(new[] { 7L }, await LoggedAsync(log));
    }

    [Fact]
    public async Task TriggerOnAMissingTableIsRejected()
    {
        var orders = new SqlObjectName("warehouse", Unique("missing"));
        var log = new SqlObjectName("warehouse", Unique("log"));
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert);

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger)));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));
    }

    [Fact]
    public async Task TriggerNameAlreadyUsedOnAnotherTableIsRejected()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var (others, _) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert);
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Controller.ExecuteAsync(
            new CreateOrReplaceTriggerCommand(new SqlTrigger
            {
                Name = trigger.Name,
                Table = others,
                Events = SqlTriggerEvents.Insert,
                Definition = trigger.Definition,
            })));

        var actual = await Controller.QueryAsync(new GetTriggerQuery(trigger.Name));
        Assert.NotNull(actual);
        Assert.Equal(orders, actual.Table);
    }

    [Fact]
    public async Task TriggerNamedLikeAnExistingFunctionIsRejectedAndTheFunctionIsKept()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var function = new SqlFunction
        {
            Name = new SqlObjectName("warehouse", Unique("fn")),
            ReturnKind = SqlDataKind.Int64,
            Definition = "SELECT CAST(42 AS bigint)",
        };
        await Controller.ExecuteAsync(new CreateOrReplaceFunctionCommand(function));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Controller.ExecuteAsync(
            new CreateOrReplaceTriggerCommand(new SqlTrigger
            {
                Name = function.Name,
                Table = orders,
                Events = SqlTriggerEvents.Insert,
                Definition = LogTrigger(orders, log, SqlTriggerEvents.Insert).Definition,
            })));

        Assert.NotNull(await Controller.QueryAsync(new GetFunctionQuery(function.Name)));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(function.Name, SqlObjectKind.Trigger)));
    }

    public static TheoryData<string, SqlTriggerEvents, string, string> InvalidTriggers => new()
    {
        { "no events", SqlTriggerEvents.None, "warehouse", "SELECT 1;" },
        { "unknown event", (SqlTriggerEvents)8, "warehouse", "SELECT 1;" },
        { "no statements", SqlTriggerEvents.Insert, "warehouse", "  " },
        { "another schema", SqlTriggerEvents.Insert, "transform", "SELECT 1;" },
    };

    [Theory]
    [MemberData(nameof(InvalidTriggers))]
    public async Task InvalidTriggerIsRejected(string reason, SqlTriggerEvents events, string schema, string definition)
    {
        var (orders, _) = await CreateOrdersAndLogAsync();
        var trigger = new SqlTrigger
        {
            Name = new SqlObjectName(schema, Unique("tr")),
            Table = orders,
            Events = events,
            Definition = definition,
        };

        await Assert.ThrowsAsync<ArgumentException>(
            () => Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(trigger)));

        Assert.False(
            await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)), reason);
    }

    [Fact]
    public async Task TriggerWithAnUnsafeNameIsRejected()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(
            new CreateOrReplaceTriggerCommand(new SqlTrigger
            {
                Name = new SqlObjectName("warehouse", "tr; DROP TABLE x"),
                Table = orders,
                Events = SqlTriggerEvents.Insert,
                Definition = LogTrigger(orders, log, SqlTriggerEvents.Insert).Definition,
            })));
    }

    [Fact]
    public async Task PreviewDescribesTheTriggerAndCreatesNothing()
    {
        var (orders, log) = await CreateOrdersAndLogAsync();
        var trigger = LogTrigger(orders, log, SqlTriggerEvents.Insert | SqlTriggerEvents.Delete);

        var preview = await Controller.QueryAsync(
            new PreviewBatchQuery([new CreateOrReplaceTriggerCommand(trigger)]));

        Assert.True(preview.WouldSucceed, preview.Failure?.Reason);
        var step = Assert.Single(preview.Steps);
        Assert.Contains("insert, delete", step.Description);
        Assert.NotEmpty(step.Statements);
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(trigger.Name, SqlObjectKind.Trigger)));
    }
}
