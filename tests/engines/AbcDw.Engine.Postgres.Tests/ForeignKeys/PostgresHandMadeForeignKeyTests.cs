using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.Postgres.Tests;

/// <summary>
/// Behaviour specific to PostgreSQL: which foreign keys made outside ABCDw a table reads back with.
/// </summary>
public sealed class PostgresHandMadeForeignKeyTests(PostgresFixture postgres)
{
    [Fact]
    public async Task ForeignKeysTheModelCannotDescribeAreLeftOut()
    {
        var customers = new SqlObjectName("warehouse", SqlEngineFixture.Unique("customers"));
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("invoices"));
        var parent = $"\"{customers.Schema}\".\"{customers.Name}\"";
        var plain = SqlEngineFixture.Unique("fk_plain");
        var cascading = SqlEngineFixture.Unique("fk_cascading");
        await postgres.ExecuteAsync(
            $"""
            CREATE TABLE {parent} (id bigint PRIMARY KEY);
            CREATE TABLE "{name.Schema}"."{name.Name}" (
                invoice_id bigint PRIMARY KEY,
                a bigint CONSTRAINT "{plain}" REFERENCES {parent} (id),
                b bigint CONSTRAINT "{cascading}" REFERENCES {parent} (id) ON DELETE CASCADE,
                c bigint REFERENCES {parent} (id) ON UPDATE SET NULL,
                e bigint REFERENCES {parent} (id) ON DELETE SET NULL,
                f bigint REFERENCES {parent} (id) ON DELETE CASCADE ON UPDATE CASCADE,
                d bigint REFERENCES {parent} (id) DEFERRABLE);
            """);

        var actual = await postgres.Controller.QueryAsync(new GetTableQuery(name));

        Assert.NotNull(actual);
        Assert.Equal(new[] { cascading, plain }, actual.ForeignKeys.Select(foreignKey => foreignKey.Name));
        Assert.Equal(SqlForeignKeyAction.Cascade, actual.ForeignKeys[0].OnDelete);
        Assert.Equal(SqlForeignKeyAction.NoAction, actual.ForeignKeys[1].OnDelete);
        Assert.Equal(new[] { new SqlColumnName("a") }, actual.ForeignKeys[1].Columns);
        Assert.Equal(customers, actual.ForeignKeys[1].ReferencedTable);
        Assert.Equal(new[] { new SqlColumnName("id") }, actual.ForeignKeys[1].ReferencedColumns);
    }
}
