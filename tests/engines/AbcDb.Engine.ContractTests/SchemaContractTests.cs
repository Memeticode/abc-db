using Xunit;

namespace AbcDb.Engine.ContractTests;

public abstract class SchemaContractTests(SqlEngineFixture engine) : SqlContractTests(engine)
{
    [Fact]
    public async Task CreatedSchemaExistsAndCanHoldATable()
    {
        var schema = Unique("sales");
        Assert.False(await Controller.QueryAsync(new SchemaExistsQuery(schema)));

        await Controller.ExecuteAsync(new CreateSchemaCommand(schema));

        Assert.True(await Controller.QueryAsync(new SchemaExistsQuery(schema)));

        var table = new SqlObjectName(schema, "orders");
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));
        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(table, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task CreatingAnExistingSchemaKeepsItsContents()
    {
        var schema = Unique("sales");
        var table = new SqlObjectName(schema, "orders");
        await Controller.ExecuteAsync(new CreateSchemaCommand(schema));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(table)));

        await Controller.ExecuteAsync(new CreateSchemaCommand(schema));

        Assert.True(await Controller.QueryAsync(new ObjectExistsQuery(table, SqlObjectKind.Table)));
    }
}
