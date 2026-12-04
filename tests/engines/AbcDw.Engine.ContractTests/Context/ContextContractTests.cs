using Xunit;

namespace AbcDw.Engine.ContractTests;

/// <summary>
/// A <see cref="SqlContext"/> given with a command is known to the database while the command
/// runs, where a trigger reads it through the expressions of <see cref="ISqlDialect"/>.
/// </summary>
public abstract class ContextContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    private static readonly SqlColumnName[] OrderId = [new("order_id")];

    /// <summary>
    /// Creates an orders table and a log table, with a trigger that writes the context of each
    /// insert into the log.
    /// </summary>
    private async Task<(SqlObjectName Orders, SqlObjectName Log)> CreateOrdersWithContextLogAsync()
    {
        var orders = new SqlObjectName("warehouse", Unique("orders"));
        var log = new SqlObjectName("warehouse", Unique("log"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(orders)));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = log,
            Columns =
            [
                new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64 },
                new SqlColumn { Name = new("who"), DataKind = SqlDataKind.String },
                new SqlColumn { Name = new("why"), DataKind = SqlDataKind.String },
            ],
            KeyColumns = [],
        }));

        var dialect = Controller.Dialect;
        await Controller.ExecuteAsync(new CreateOrReplaceTriggerCommand(new SqlTrigger
        {
            Name = new SqlObjectName("warehouse", Unique("tr")),
            Table = orders,
            Events = SqlTriggerEvents.Insert,
            Definition =
                $"INSERT INTO {dialect.Quote(log)} (order_id, who, why) " +
                $"SELECT order_id, {dialect.ContextUser}, {dialect.ContextComment} FROM inserted;",
        }));
        return (orders, log);
    }

    private static InsertRowsCommand Insert(SqlObjectName orders, long id) => new(orders, OrderId, [[id]]);

    /// <summary>What the trigger logged, in order of order ID, as the user and the comment.</summary>
    private async Task<(string? Who, string? Why)[]> LoggedAsync(SqlObjectName log) =>
        (await RowsAsync(log, "order_id", "who", "why"))
            .OrderBy(row => (long)row[0]!)
            .Select(row => ((string?)row[1], (string?)row[2]))
            .ToArray();

    [Fact]
    public async Task TriggerReadsTheContextOfTheCommandThatRanIt()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();

        await Controller.ExecuteAsync(Insert(orders, 1), new SqlContext { User = "ada", Comment = "First order" });
        await Controller.ExecuteAsync(Insert(orders, 2), new SqlContext { User = "grace" });
        await Controller.ExecuteAsync(Insert(orders, 3), new SqlContext { Comment = "No user" });

        Assert.Equal(
            new (string?, string?)[] { ("ada", "First order"), ("grace", null), (null, "No user") },
            await LoggedAsync(log));
    }

    [Fact]
    public async Task CommandWithNoContextSeesNoneEvenRightAfterOneThatHadAContext()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();

        // The connections are pooled, so the later commands are likely to reuse the first one's.
        await Controller.ExecuteAsync(Insert(orders, 1), new SqlContext { User = "ada", Comment = "First order" });
        await Controller.ExecuteAsync(Insert(orders, 2));
        await Controller.ExecuteAsync(Insert(orders, 3), new SqlContext());
        await Controller.ExecuteAsync(Insert(orders, 4), new SqlContext { User = "  ", Comment = "" });
        await Controller.ExecuteAsync(new BatchCommand([Insert(orders, 5)]));
        await using (var batch = await Controller.BeginBatchAsync())
        {
            await batch.ExecuteAsync(Insert(orders, 6));
            await batch.CommitAsync();
        }

        Assert.Equal(
            new (string?, string?)[]
            {
                ("ada", "First order"), (null, null), (null, null), (null, null), (null, null), (null, null),
            },
            await LoggedAsync(log));
    }

    [Fact]
    public async Task ContextTextIsKeptExactlyWhateverItHolds()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();
        var user = "O'Brien \"the\" user; DROP TABLE x; -- Ærø 用户";
        var longest = new SqlContext
        {
            User = new string('u', SqlContext.MaxUserLength),
            Comment = new string('c', SqlContext.MaxCommentLength),
        };

        await Controller.ExecuteAsync(Insert(orders, 1), new SqlContext { User = user, Comment = "Line one\nLine two" });
        await Controller.ExecuteAsync(Insert(orders, 2), longest);

        Assert.Equal(
            new (string?, string?)[] { (user, "Line one\nLine two"), (longest.User, longest.Comment) },
            await LoggedAsync(log));
    }

    [Fact]
    public async Task BatchHasOneContextForAllOfItsCommands()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();

        await Controller.ExecuteAsync(
            new BatchCommand([Insert(orders, 1), Insert(orders, 2)]), new SqlContext { User = "ada" });
        await using (var batch = await Controller.BeginBatchAsync(new SqlContext { User = "grace", Comment = "By hand" }))
        {
            await batch.ExecuteAsync(Insert(orders, 3));
            await batch.ExecuteAsync(new BatchCommand([Insert(orders, 4)]));
            await batch.CommitAsync();
        }

        Assert.Equal(
            new (string?, string?)[] { ("ada", null), ("ada", null), ("grace", "By hand"), ("grace", "By hand") },
            await LoggedAsync(log));
    }

    [Fact]
    public async Task CommandsThatRunAtTheSameTimeEachSeeTheirOwnContext()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();

        await Task.WhenAll(Enumerable.Range(1, 12).Select(id => Controller.ExecuteAsync(
            Insert(orders, id), id % 3 == 0 ? null : new SqlContext { User = $"user{id}" })));

        Assert.Equal(
            Enumerable.Range(1, 12).Select(id => (id % 3 == 0 ? null : $"user{id}", (string?)null)).ToArray(),
            await LoggedAsync(log));
    }

    [Fact]
    public async Task PreviewRunsWithItsContextAndLeavesNothingBehind()
    {
        var (orders, log) = await CreateOrdersWithContextLogAsync();

        var preview = await Controller.QueryAsync(
            new PreviewBatchQuery([Insert(orders, 1)]), new SqlContext { User = "ada" });
        await Controller.ExecuteAsync(Insert(orders, 2));

        Assert.True(preview.WouldSucceed, preview.Failure?.Reason);
        Assert.Equal(new (string?, string?)[] { (null, null) }, await LoggedAsync(log));
    }

    [Fact]
    public async Task QueryTakesAContextAndAnswersAsItDoesWithout()
    {
        var (orders, _) = await CreateOrdersWithContextLogAsync();
        await Controller.ExecuteAsync(Insert(orders, 1));

        var rows = await Controller.QueryAsync(
            new GetRowsQuery(orders, 10) { Columns = OrderId }, new SqlContext { User = "ada", Comment = "Looking" });

        Assert.Equal(1L, Assert.Single(rows.Rows)[0]);
    }
}
