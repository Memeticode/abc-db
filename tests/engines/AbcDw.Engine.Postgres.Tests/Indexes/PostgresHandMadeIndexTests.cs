using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.Postgres.Tests;

/// <summary>
/// Behaviour specific to PostgreSQL: which indexes made outside ABCDw a table reads back with.
/// </summary>
public sealed class PostgresHandMadeIndexTests(PostgresFixture postgres)
{
    [Fact]
    public async Task IndexesTheModelCannotDescribeAreLeftOut()
    {
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("orders"));
        var table = $"\"{name.Schema}\".\"{name.Name}\"";
        var declared = SqlEngineFixture.Unique("ix_declared");
        await postgres.ExecuteAsync(
            $"""
            CREATE TABLE {table} (order_id bigint PRIMARY KEY, customer text, amount numeric, code text UNIQUE);
            CREATE INDEX "{declared}" ON {table} (customer ASC NULLS FIRST, amount DESC NULLS LAST);
            CREATE INDEX ON {table} (customer);
            CREATE INDEX ON {table} (amount) WHERE amount > 0;
            CREATE INDEX ON {table} (lower(customer));
            CREATE INDEX ON {table} USING hash (customer);
            CREATE UNIQUE INDEX ON {table} (customer, amount);
            """);

        var actual = await postgres.Controller.QueryAsync(new GetTableQuery(name));

        Assert.NotNull(actual);
        var index = Assert.Single(actual.Indexes);
        Assert.Equal(declared, index.Name);
        Assert.Equal(
            new[] { new SqlSort(new("customer")), new SqlSort(new("amount"), Descending: true) },
            index.KeyColumns);
        Assert.False(index.IsUnique);
    }
}
