using System.Data.Common;
using Xunit;

namespace AbcDw.Engine.ContractTests;

public abstract class ForeignKeyContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    /// <summary>A customers table keyed on a text <c>code</c>, with a unique index on <c>email</c>.</summary>
    private static SqlTable CustomersTable(SqlObjectName name) => new()
    {
        Name = name,
        Columns =
        [
            new SqlColumn { Name = new("code"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("region"), DataKind = SqlDataKind.Int32 },
            new SqlColumn { Name = new("email"), DataKind = SqlDataKind.String },
        ],
        KeyColumns = [new("code")],
        Indexes =
        [
            new SqlIndex { Name = Unique("ux_email"), KeyColumns = [new SqlSort(new("email"))], IsUnique = true },
        ],
    };

    /// <summary>An invoices table with the given foreign keys.</summary>
    private static SqlTable InvoicesTable(SqlObjectName name, params SqlForeignKey[] foreignKeys) => new()
    {
        Name = name,
        Columns =
        [
            new SqlColumn { Name = new("invoice_id"), DataKind = SqlDataKind.Int64, IsNullable = false },
            new SqlColumn { Name = new("customer_code"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64 },
            new SqlColumn { Name = new("contact_email"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("quantity"), DataKind = SqlDataKind.Int32 },
            new SqlColumn { Name = new("details"), DataKind = SqlDataKind.JSON },
        ],
        KeyColumns = [new("invoice_id")],
        ForeignKeys = foreignKeys,
    };

    private static SqlForeignKey ForeignKey(
        string name,
        SqlObjectName referencedTable,
        string column,
        string referencedColumn,
        SqlForeignKeyAction onDelete = SqlForeignKeyAction.NoAction) => new()
    {
        Name = name,
        Columns = [new(column)],
        ReferencedTable = referencedTable,
        ReferencedColumns = [new(referencedColumn)],
        OnDelete = onDelete,
    };

    /// <summary>A table keyed on <c>id</c> whose <c>parent_id</c> columns each cascade from one of the given tables.</summary>
    private async Task<SqlObjectName> CreateCascadingChildAsync(string prefix, params SqlObjectName[] parents)
    {
        var name = new SqlObjectName("warehouse", Unique(prefix));
        await Controller.ExecuteAsync(new CreateTableCommand(CascadingChild(name, parents)));
        return name;
    }

    private static SqlTable CascadingChild(SqlObjectName name, params SqlObjectName[] parents) => new()
    {
        Name = name,
        Columns = parents
            .Select((_, i) => new SqlColumn { Name = new($"parent_id{i}"), DataKind = SqlDataKind.Int64 })
            .Prepend(new SqlColumn { Name = new("id"), DataKind = SqlDataKind.Int64, IsNullable = false })
            .ToArray(),
        KeyColumns = [new("id")],
        ForeignKeys = parents
            .Select((parent, i) => ForeignKey(Unique("fk"), parent, $"parent_id{i}", "id", SqlForeignKeyAction.Cascade))
            .ToArray(),
    };

    private async Task<SqlObjectName> CreateCustomersAsync()
    {
        var name = new SqlObjectName("warehouse", Unique("customers"));
        await Controller.ExecuteAsync(new CreateTableCommand(CustomersTable(name)));
        return name;
    }

    private async Task<SqlObjectName> CreateOrdersAsync()
    {
        var name = new SqlObjectName("warehouse", Unique("orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(name)));
        return name;
    }

    [Fact]
    public async Task CreatedTableReadsBackWithItsForeignKeysInNameOrder()
    {
        var customers = await CreateCustomersAsync();
        var orders = await CreateOrdersAsync();
        var toCustomer = ForeignKey(Unique("fk_b"), customers, "customer_code", "code");
        var toOrder = ForeignKey(Unique("fk_a"), orders, "order_id", "order_id");
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, toCustomer, toOrder)));

        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        Assert.Equal(2, table.ForeignKeys.Count);
        AssertSameForeignKey(toOrder, table.ForeignKeys[0]);
        AssertSameForeignKey(toCustomer, table.ForeignKeys[1]);

        // A foreign key is not an index, and it does not change what its columns are.
        Assert.Empty(table.Indexes);
        Assert.Equal(SqlDataKind.String, table.Columns[1].DataKind);
        Assert.True(table.Columns[1].IsNullable);
    }

    [Fact]
    public async Task TableWithoutForeignKeysReadsBackWithNone()
    {
        var customers = await CreateCustomersAsync();

        var table = await Controller.QueryAsync(new GetTableQuery(customers));

        Assert.NotNull(table);
        Assert.Empty(table.ForeignKeys);
    }

    [Fact]
    public async Task RowMustReferToAnExistingRowUnlessItHoldsNull()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        await Controller.ExecuteAsync(new CreateTableCommand(
            InvoicesTable(name, ForeignKey(Unique("fk"), customers, "customer_code", "code"))));
        await Engine.InsertRowsAsync(customers, ["code"], ["ACME"]);

        await Engine.InsertRowsAsync(name, ["invoice_id", "customer_code"], [1L, "ACME"], [2L, null]);
        await Assert.ThrowsAnyAsync<DbException>(
            () => Engine.InsertRowsAsync(name, ["invoice_id", "customer_code"], [3L, "NOBODY"]));

        Assert.Equal(
            new object?[][] { new object?[] { 1L, "ACME" }, new object?[] { 2L, null } },
            await RowsAsync(name, "invoice_id", "customer_code"));
    }

    [Fact]
    public async Task ForeignKeyCanReferToTheKeyOfAUniqueIndex()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var foreignKey = ForeignKey(Unique("fk"), customers, "contact_email", "email");

        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, foreignKey)));
        await Engine.InsertRowsAsync(customers, ["code", "email"], ["ACME", "hello@acme.example"]);

        await Engine.InsertRowsAsync(name, ["invoice_id", "contact_email"], [1L, "hello@acme.example"]);
        await Assert.ThrowsAnyAsync<DbException>(
            () => Engine.InsertRowsAsync(name, ["invoice_id", "contact_email"], [2L, "other@acme.example"]));
    }

    [Fact]
    public async Task ForeignKeyCanMatchSeveralColumns()
    {
        var lines = new SqlObjectName("warehouse", Unique("order_lines"));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = lines,
            Columns =
            [
                new SqlColumn { Name = new("order_code"), DataKind = SqlDataKind.String },
                new SqlColumn { Name = new("line_number"), DataKind = SqlDataKind.Int32 },
            ],
            KeyColumns = [new("order_code"), new("line_number")],
        }));
        var foreignKey = new SqlForeignKey
        {
            Name = Unique("fk"),
            Columns = [new("customer_code"), new("quantity")],
            ReferencedTable = lines,
            ReferencedColumns = [new("order_code"), new("line_number")],
        };
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, foreignKey)));
        await Engine.InsertRowsAsync(lines, ["order_code", "line_number"], ["A-1", 1]);

        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        AssertSameForeignKey(foreignKey, Assert.Single(table.ForeignKeys));
        await Engine.InsertRowsAsync(name, ["invoice_id", "customer_code", "quantity"], [1L, "A-1", 1]);
        await Assert.ThrowsAnyAsync<DbException>(
            () => Engine.InsertRowsAsync(name, ["invoice_id", "customer_code", "quantity"], [2L, "A-1", 2]));
    }

    [Fact]
    public async Task TableCanReferToItself()
    {
        var name = new SqlObjectName("warehouse", Unique("employees"));
        var foreignKey = ForeignKey(Unique("fk"), name, "manager_id", "employee_id");

        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = name,
            Columns =
            [
                new SqlColumn { Name = new("employee_id"), DataKind = SqlDataKind.Int64, IsNullable = false },
                new SqlColumn { Name = new("manager_id"), DataKind = SqlDataKind.Int64 },
            ],
            KeyColumns = [new("employee_id")],
            ForeignKeys = [foreignKey],
        }));

        await Engine.InsertRowsAsync(name, ["employee_id", "manager_id"], [1L, null], [2L, 1L]);
        await Assert.ThrowsAnyAsync<DbException>(
            () => Engine.InsertRowsAsync(name, ["employee_id", "manager_id"], [3L, 99L]));
        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        AssertSameForeignKey(foreignKey, Assert.Single(table.ForeignKeys));
    }

    [Fact]
    public async Task ReferencedTableCannotBeDroppedUntilTheTableReferringToItIs()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        await Controller.ExecuteAsync(new CreateTableCommand(
            InvoicesTable(name, ForeignKey(Unique("fk"), customers, "customer_code", "code"))));

        await Assert.ThrowsAnyAsync<DbException>(
            () => Controller.ExecuteAsync(new DropObjectCommand(customers, SqlObjectKind.Table)));
        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(customers, SqlObjectKind.Table)));

        await Controller.ExecuteAsync(new DropObjectCommand(name, SqlObjectKind.Table));
        await Controller.ExecuteAsync(new DropObjectCommand(customers, SqlObjectKind.Table));
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(customers, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task ReferencedRowCannotBeDeletedByDefault()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var foreignKey = ForeignKey(Unique("fk"), customers, "customer_code", "code");
        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, foreignKey)));
        await Engine.InsertRowsAsync(customers, ["code"], ["ACME"]);
        await Engine.InsertRowsAsync(name, ["invoice_id", "customer_code"], [1L, "ACME"]);

        await Assert.ThrowsAnyAsync<DbException>(() => Engine.DeleteRowsAsync(customers));

        Assert.Single(await RowsAsync(customers, "code"));
        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        Assert.Equal(SqlForeignKeyAction.NoAction, Assert.Single(table.ForeignKeys).OnDelete);
    }

    [Fact]
    public async Task CascadingForeignKeyDeletesTheRowsThatReferToADeletedRow()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var foreignKey = ForeignKey(Unique("fk"), customers, "customer_code", "code", SqlForeignKeyAction.Cascade);
        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, foreignKey)));
        await Engine.InsertRowsAsync(customers, ["code"], ["ACME"]);
        await Engine.InsertRowsAsync(name, ["invoice_id", "customer_code"], [1L, "ACME"], [2L, "ACME"], [3L, null]);

        await Engine.DeleteRowsAsync(customers);

        // The row that referred to nothing is still there.
        Assert.Equal(
            new object?[][] { new object?[] { 3L, null } },
            await RowsAsync(name, "invoice_id", "customer_code"));
        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        AssertSameForeignKey(foreignKey, Assert.Single(table.ForeignKeys));
    }

    [Fact]
    public async Task CascadingForeignKeyStillRejectsARowThatRefersToAMissingRow()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(
            name, ForeignKey(Unique("fk"), customers, "customer_code", "code", SqlForeignKeyAction.Cascade))));

        await Assert.ThrowsAnyAsync<DbException>(
            () => Engine.InsertRowsAsync(name, ["invoice_id", "customer_code"], [1L, "NOBODY"]));
    }

    [Fact]
    public async Task DeleteCascadesThroughAChainOfTables()
    {
        var top = await CreateCascadingChildAsync("top");
        var middle = await CreateCascadingChildAsync("middle", top);
        var bottom = await CreateCascadingChildAsync("bottom", middle);
        await Engine.InsertRowsAsync(top, ["id"], [1L]);
        await Engine.InsertRowsAsync(middle, ["id", "parent_id0"], [10L, 1L]);
        await Engine.InsertRowsAsync(bottom, ["id", "parent_id0"], [100L, 10L], [101L, 10L]);

        await Engine.DeleteRowsAsync(top);

        Assert.Empty(await RowsAsync(middle, "id"));
        Assert.Empty(await RowsAsync(bottom, "id"));
    }

    [Fact]
    public async Task TableCanCascadeFromSeveralUnrelatedTables()
    {
        var left = await CreateCascadingChildAsync("left");
        var right = await CreateCascadingChildAsync("right");

        var bottom = await CreateCascadingChildAsync("bottom", left, right);

        var table = await Controller.QueryAsync(new GetTableQuery(bottom));
        Assert.NotNull(table);
        Assert.Equal(2, table.ForeignKeys.Count);
        Assert.All(table.ForeignKeys, foreignKey => Assert.Equal(SqlForeignKeyAction.Cascade, foreignKey.OnDelete));
    }

    [Fact]
    public async Task TableCanCascadeFromATableAndAlsoReferToItWithoutCascading()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(
            name,
            ForeignKey(Unique("fk_a"), customers, "customer_code", "code", SqlForeignKeyAction.Cascade),
            ForeignKey(Unique("fk_b"), customers, "contact_email", "email"))));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task TwoCascadingForeignKeysToOneTableAreRejected()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(
            name,
            ForeignKey(Unique("fk_a"), customers, "customer_code", "code", SqlForeignKeyAction.Cascade),
            ForeignKey(Unique("fk_b"), customers, "contact_email", "email", SqlForeignKeyAction.Cascade)))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task TwoCascadingRoutesToOneTableThroughOtherTablesAreRejected()
    {
        var top = await CreateCascadingChildAsync("top");
        var left = await CreateCascadingChildAsync("left", top);
        var right = await CreateCascadingChildAsync("right", top);
        var name = new SqlObjectName("warehouse", Unique("bottom"));

        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => Controller.ExecuteAsync(new CreateTableCommand(CascadingChild(name, left, right))));

        Assert.Contains(top.Name, error.Message);
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task CascadingForeignKeyFromATableToItselfIsRejected()
    {
        var name = new SqlObjectName("warehouse", Unique("employees"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => Controller.ExecuteAsync(new CreateTableCommand(CascadingChild(name, name))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task ForeignKeyToAMissingTableIsRejected()
    {
        var missing = new SqlObjectName("warehouse", Unique("missing"));
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<InvalidOperationException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey(Unique("fk"), missing, "customer_code", "code")))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task ForeignKeyToAMissingColumnIsRejected()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey(Unique("fk"), customers, "customer_code", "nope")))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task ForeignKeyBetweenDifferentKindsOfValueIsRejected()
    {
        var orders = await CreateOrdersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        // quantity holds Int32 values and order_id holds Int64 values.
        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey(Unique("fk"), orders, "quantity", "order_id")))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task ForeignKeyToColumnsThatAreNotUniqueIsRejectedByTheDatabase()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAnyAsync<DbException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey(Unique("fk"), customers, "quantity", "region")))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    public static TheoryData<string, SqlForeignKey> InvalidForeignKeys
    {
        get
        {
            var target = new SqlObjectName("warehouse", "anything");
            return new()
            {
                {
                    "no columns",
                    new SqlForeignKey { Name = "fk_bad", Columns = [], ReferencedTable = target, ReferencedColumns = [] }
                },
                {
                    "fewer referenced columns",
                    new SqlForeignKey
                    {
                        Name = "fk_bad",
                        Columns = [new("customer_code"), new("order_id")],
                        ReferencedTable = target,
                        ReferencedColumns = [new("code")],
                    }
                },
                { "unknown column", ForeignKey("fk_bad", target, "missing", "code") },
                {
                    "column listed twice",
                    new SqlForeignKey
                    {
                        Name = "fk_bad",
                        Columns = [new("order_id"), new("order_id")],
                        ReferencedTable = target,
                        ReferencedColumns = [new("a"), new("b")],
                    }
                },
                {
                    "referenced column listed twice",
                    new SqlForeignKey
                    {
                        Name = "fk_bad",
                        Columns = [new("order_id"), new("invoice_id")],
                        ReferencedTable = target,
                        ReferencedColumns = [new("a"), new("a")],
                    }
                },
                { "JSON column", ForeignKey("fk_bad", target, "details", "code") },
            };
        }
    }

    [Theory]
    [MemberData(nameof(InvalidForeignKeys))]
    public async Task InvalidForeignKeyIsRejectedAndNoTableIsCreated(string reason, SqlForeignKey foreignKey)
    {
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(name, foreignKey))));

        Assert.False(
            await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)), reason);
    }

    [Fact]
    public async Task ForeignKeyWithAnUnsafeNameIsRejected()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey("fk bad", customers, "customer_code", "code")))));
    }

    [Fact]
    public async Task TwoForeignKeysWithOneNameAreRejected()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var foreignKey = Unique("fk");

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(new CreateTableCommand(InvoicesTable(
            name,
            ForeignKey(foreignKey, customers, "customer_code", "code"),
            ForeignKey(foreignKey, customers, "contact_email", "email")))));
    }

    [Fact]
    public async Task ForeignKeyNamedLikeItsTableIsRejected()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(
            new CreateTableCommand(InvoicesTable(name, ForeignKey(name.Name, customers, "customer_code", "code")))));
    }

    [Fact]
    public async Task GeneratedCreateTableProcedureCreatesTheForeignKeysToo()
    {
        var customers = new SqlObjectName("warehouse", Unique("customers"));
        var table = new SqlObjectName("warehouse", Unique("invoices"));
        var procedure = new SqlObjectName("transform", Unique("up_create"));
        var foreignKey = ForeignKey(Unique("fk"), customers, "customer_code", "code");

        // The procedure can be generated before the referenced table exists.
        await Controller.ExecuteAsync(
            new GenerateCreateTableProcedureCommand(procedure, InvoicesTable(table, foreignKey)));
        await Controller.ExecuteAsync(new CreateTableCommand(CustomersTable(customers)));
        await Controller.ExecuteAsync(new ExecuteProcedureCommand(procedure));

        var actual = await Controller.QueryAsync(new GetTableQuery(table));
        Assert.NotNull(actual);
        AssertSameForeignKey(foreignKey, Assert.Single(actual.ForeignKeys));
    }

    [Fact]
    public async Task GeneratedCreateTableProcedureChecksAReferencedTableThatExists()
    {
        var orders = await CreateOrdersAsync();
        var table = new SqlObjectName("warehouse", Unique("invoices"));
        var procedure = new SqlObjectName("transform", Unique("up_create"));

        await Assert.ThrowsAsync<ArgumentException>(() => Controller.ExecuteAsync(new GenerateCreateTableProcedureCommand(
            procedure, InvoicesTable(table, ForeignKey(Unique("fk"), orders, "quantity", "order_id")))));

        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(procedure, SqlObjectKind.Procedure)));
    }

    [Fact]
    public async Task PreviewDescribesTheForeignKeysAndCreatesNothing()
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var command = new CreateTableCommand(
            InvoicesTable(name, ForeignKey(Unique("fk"), customers, "customer_code", "code")));

        var preview = await Controller.QueryAsync(new PreviewBatchQuery([command]));

        Assert.True(preview.WouldSucceed, preview.Failure?.Reason);
        Assert.Contains("and foreign keys", Assert.Single(preview.Steps).Description);
        Assert.False(await Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task BatchCanCreateAReferencedTableAndTheTableReferringToItTogether()
    {
        var customers = new SqlObjectName("warehouse", Unique("customers"));
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var foreignKey = ForeignKey(Unique("fk"), customers, "customer_code", "code");

        await Controller.ExecuteAsync(new BatchCommand(
        [
            new CreateTableCommand(CustomersTable(customers)),
            new CreateTableCommand(InvoicesTable(name, foreignKey)),
        ]));

        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        AssertSameForeignKey(foreignKey, Assert.Single(table.ForeignKeys));
    }

    [Theory]
    [InlineData("customer_code")]
    [InlineData("order_id")]
    [InlineData("quantity")]
    public async Task ColumnUsedByAForeignKeyOrAnIndexCannotBeDropped(string column)
    {
        var customers = await CreateCustomersAsync();
        var name = new SqlObjectName("warehouse", Unique("invoices"));
        var invoices = InvoicesTable(name, ForeignKey(Unique("fk"), customers, "customer_code", "code"));
        await Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = invoices.Name,
            Columns = invoices.Columns,
            KeyColumns = invoices.KeyColumns,
            ForeignKeys = invoices.ForeignKeys,
            Indexes =
            [
                new SqlIndex
                {
                    Name = Unique("ix"),
                    KeyColumns = [new SqlSort(new("order_id"))],
                    IncludedColumns = [new("quantity")],
                },
            ],
        }));

        await Assert.ThrowsAsync<InvalidOperationException>(
            () => Controller.ExecuteAsync(new AlterTableCommand(name) { DropColumns = [new(column)] }));

        var table = await Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        Assert.Contains(column, ColumnNames(table.Columns));
        Assert.Single(table.ForeignKeys);
        Assert.Single(table.Indexes);

        // A column nothing uses can still be dropped.
        await Controller.ExecuteAsync(new AlterTableCommand(name) { DropColumns = [new("contact_email")] });
    }

    private static void AssertSameForeignKey(SqlForeignKey expected, SqlForeignKey actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Columns, actual.Columns);
        Assert.Equal(expected.ReferencedTable, actual.ReferencedTable);
        Assert.Equal(expected.ReferencedColumns, actual.ReferencedColumns);
        Assert.Equal(expected.OnDelete, actual.OnDelete);
    }
}
