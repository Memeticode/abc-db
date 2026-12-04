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
}
