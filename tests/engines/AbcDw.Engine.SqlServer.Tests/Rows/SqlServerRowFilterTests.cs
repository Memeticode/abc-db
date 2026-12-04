using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.SqlServer.Tests;

/// <summary>Behaviour specific to SQL Server: text filters are built on LIKE patterns.</summary>
public sealed class SqlServerRowFilterTests(SqlServerFixture sqlServer)
{
    private static SqlTable Table(SqlObjectName name) => new()
    {
        Name = name,
        Columns = [new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }],
    };

    [Fact]
    public async Task ContainsTreatsSquareBracketsAsOrdinaryText()
    {
        // In a SQL Server LIKE pattern, [abc] matches any one of those characters.
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("labels"));
        await sqlServer.Controller.ExecuteAsync(new CreateTableCommand(Table(name)));
        await sqlServer.InsertRowsAsync(name, ["label"], ["size [a]"], ["size a"]);

        var result = await sqlServer.Controller.QueryAsync(new GetRowsQuery(name, limit: 10)
        {
            Filters = [new SqlFilter(new("label"), SqlFilterOperator.Contains, "[a]")],
        });

        Assert.Equal(new object?[] { "size [a]" }, result.Rows.Select(row => row[0]).ToArray());
    }
}
