using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.SqlServer.Tests;

/// <summary>
/// Behaviour specific to SQL Server: which indexes made outside ABCDw a table reads back with.
/// </summary>
public sealed class SqlServerHandMadeIndexTests(SqlServerFixture sqlServer)
{
    [Fact]
    public async Task IndexesTheModelCannotDescribeAreLeftOut()
    {
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("orders"));
        var table = $"[{name.Schema}].[{name.Name}]";
        await sqlServer.ExecuteAsync(
            $"""
            CREATE TABLE {table} (
                order_id bigint PRIMARY KEY, customer nvarchar(450), amount decimal(38, 10), code nvarchar(50) UNIQUE);
            CREATE INDEX ix_plain ON {table} (customer, amount DESC) INCLUDE (code);
            CREATE INDEX ix_filtered ON {table} (amount) WHERE amount > 0;
            CREATE NONCLUSTERED COLUMNSTORE INDEX ix_columnstore ON {table} (amount);
            """);

        var actual = await sqlServer.Controller.QueryAsync(new GetTableQuery(name));

        Assert.NotNull(actual);
        var index = Assert.Single(actual.Indexes);
        Assert.Equal("ix_plain", index.Name);
        Assert.Equal(
            new[] { new SqlSort(new("customer")), new SqlSort(new("amount"), Descending: true) },
            index.KeyColumns);
        Assert.Equal(new[] { new SqlColumnName("code") }, index.IncludedColumns);
        Assert.False(index.IsUnique);
    }

    [Fact]
    public async Task ForeignKeysTheModelCannotDescribeAreLeftOut()
    {
        var customers = new SqlObjectName("warehouse", SqlEngineFixture.Unique("customers"));
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("invoices"));
        var parent = $"[{customers.Schema}].[{customers.Name}]";
        var table = $"[{name.Schema}].[{name.Name}]";
        var plain = SqlEngineFixture.Unique("fk_plain");
        var cascading = SqlEngineFixture.Unique("fk_cascading");
        var disabled = SqlEngineFixture.Unique("fk_disabled");
        await sqlServer.ExecuteAsync(
            $"""
            CREATE TABLE {parent} (id bigint PRIMARY KEY);
            CREATE TABLE {table} (
                invoice_id bigint PRIMARY KEY,
                a bigint CONSTRAINT [{plain}] REFERENCES {parent} (id),
                b bigint CONSTRAINT [{cascading}] REFERENCES {parent} (id) ON DELETE CASCADE,
                c bigint REFERENCES {parent} (id) ON UPDATE SET NULL,
                d bigint CONSTRAINT [{disabled}] REFERENCES {parent} (id));
            ALTER TABLE {table} NOCHECK CONSTRAINT [{disabled}];
            """);

        var actual = await sqlServer.Controller.QueryAsync(new GetTableQuery(name));

        Assert.NotNull(actual);
        Assert.Equal(new[] { cascading, plain }, actual.ForeignKeys.Select(foreignKey => foreignKey.Name));
        Assert.Equal(SqlForeignKeyAction.Cascade, actual.ForeignKeys[0].OnDelete);
        Assert.Equal(SqlForeignKeyAction.NoAction, actual.ForeignKeys[1].OnDelete);
        Assert.Equal(new[] { new SqlColumnName("a") }, actual.ForeignKeys[1].Columns);
        Assert.Equal(customers, actual.ForeignKeys[1].ReferencedTable);
        Assert.Equal(new[] { new SqlColumnName("id") }, actual.ForeignKeys[1].ReferencedColumns);
    }

    [Fact]
    public async Task SqlServerItselfRefusesTwoCascadingRoutesToOneTable()
    {
        // This is why SqlForeignKeyRules refuses such tables on every engine.
        var prefix = SqlEngineFixture.Unique("t");
        string Name(string table) => $"[warehouse].[{prefix}_{table}]";
        await sqlServer.ExecuteAsync(
            $"""
            CREATE TABLE {Name("top")} (id bigint PRIMARY KEY);
            CREATE TABLE {Name("left")} (id bigint PRIMARY KEY, top_id bigint REFERENCES {Name("top")} (id) ON DELETE CASCADE);
            CREATE TABLE {Name("right")} (id bigint PRIMARY KEY, top_id bigint REFERENCES {Name("top")} (id) ON DELETE CASCADE);
            """);

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => sqlServer.ExecuteAsync(
            $"""
            CREATE TABLE {Name("bottom")} (
                id bigint PRIMARY KEY,
                left_id bigint REFERENCES {Name("left")} (id) ON DELETE CASCADE,
                right_id bigint REFERENCES {Name("right")} (id) ON DELETE CASCADE);
            """));
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(() => sqlServer.ExecuteAsync(
            $"CREATE TABLE {Name("self")} (id bigint PRIMARY KEY, parent_id bigint REFERENCES {Name("self")} (id) ON DELETE CASCADE);"));
    }

    [Fact]
    public async Task IndexingATextColumnThatHoldsAValueTooLongToIndexFailsAndChangesNothing()
    {
        // SQL Server can index at most 450 characters of text, so indexing an existing text
        // column means giving it that size, which its values must fit.
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("notes"));
        await sqlServer.Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = name,
            Columns = [new SqlColumn { Name = new("note"), DataKind = SqlDataKind.String }],
        }));
        await sqlServer.InsertRowsAsync(name, ["note"], [new string('x', 451)]);
        var index = new SqlIndex { Name = "ix_note", KeyColumns = [new SqlSort(new("note"))] };

        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(
            () => sqlServer.Controller.ExecuteAsync(new CreateIndexCommand(name, index)));

        Assert.Null(await sqlServer.Controller.QueryAsync(new GetIndexQuery(name, index.Name)));
        // The column kept its unbounded size.
        await sqlServer.InsertRowsAsync(name, ["note"], [new string('y', 5000)]);
    }

    [Fact]
    public async Task IndexingATextColumnGivesItAnIndexableSizeOnce()
    {
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("notes"));
        await sqlServer.Controller.ExecuteAsync(new CreateTableCommand(new SqlTable
        {
            Name = name,
            Columns =
            [
                new SqlColumn { Name = new("note"), DataKind = SqlDataKind.String, IsNullable = false },
                new SqlColumn { Name = new("other"), DataKind = SqlDataKind.String },
            ],
        }));
        await sqlServer.InsertRowsAsync(name, ["note", "other"], [new string('x', 450), new string('z', 5000)]);

        await sqlServer.Controller.ExecuteAsync(new CreateIndexCommand(
            name, new SqlIndex { Name = "ix_note", KeyColumns = [new SqlSort(new("note"))], IncludedColumns = [new("other")] }));
        // A second index on the same column has nothing left to resize.
        var preview = await sqlServer.Controller.QueryAsync(new PreviewBatchQuery(
            [new CreateIndexCommand(name, new SqlIndex { Name = "ix_note_again", KeyColumns = [new SqlSort(new("note"), Descending: true)] })]));

        Assert.True(preview.WouldSucceed, preview.Failure?.Reason);
        Assert.Single(Assert.Single(preview.Steps).Statements);
        var table = await sqlServer.Controller.QueryAsync(new GetTableQuery(name));
        Assert.NotNull(table);
        Assert.False(table.Columns[0].IsNullable);
        // The indexed column is now limited; the included one is not.
        await Assert.ThrowsAsync<Microsoft.Data.SqlClient.SqlException>(
            () => sqlServer.InsertRowsAsync(name, ["note", "other"], [new string('x', 451), "short"]));
        await sqlServer.InsertRowsAsync(name, ["note", "other"], ["short", new string('z', 5000)]);
    }
}
