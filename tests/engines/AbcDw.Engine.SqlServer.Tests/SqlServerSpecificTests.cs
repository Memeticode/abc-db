using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.SqlServer.Tests;

/// <summary>Behaviour specific to SQL Server.</summary>
public sealed class SqlServerSpecificTests(SqlServerFixture sqlServer)
{
    private static SqlTable Table(SqlObjectName name) => new()
    {
        Name = name,
        Columns = [new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }],
    };

    [Fact]
    public async Task NameAtTheLimitIsAccepted()
    {
        var prefix = SqlEngineFixture.Unique("t");
        var name = new SqlObjectName("warehouse", prefix + new string('a', 128 - prefix.Length));

        await sqlServer.Controller.ExecuteAsync(new CreateTableCommand(Table(name)));

        Assert.True(await sqlServer.Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task NameLongerThanTheLimitIsRejected()
    {
        var name = new SqlObjectName("warehouse", new string('a', 129));

        await Assert.ThrowsAsync<ArgumentException>(
            () => sqlServer.Controller.ExecuteAsync(new CreateTableCommand(Table(name))));
    }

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
