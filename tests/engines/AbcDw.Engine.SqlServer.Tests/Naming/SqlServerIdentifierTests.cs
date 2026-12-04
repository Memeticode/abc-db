using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.SqlServer.Tests;

/// <summary>Behaviour specific to SQL Server: identifiers can be up to 128 characters long.</summary>
public sealed class SqlServerIdentifierTests(SqlServerFixture sqlServer)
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
}
