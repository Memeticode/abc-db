using AbcDw.Engine.ContractTests;
using Xunit;

namespace AbcDw.Engine.Postgres.Tests;

/// <summary>
/// Behaviour specific to PostgreSQL: it silently truncates identifiers longer than
/// 63 characters, so the engine rejects them instead.
/// </summary>
public sealed class PostgresIdentifierTests(PostgresFixture postgres)
{
    private static SqlTable Table(SqlObjectName name) => new()
    {
        Name = name,
        Columns = [new SqlColumn { Name = new("id"), DataKind = SqlDataKind.Int64 }],
    };

    [Fact]
    public async Task NameAtTheLimitIsAccepted()
    {
        var prefix = SqlEngineFixture.Unique("t");
        var name = new SqlObjectName("warehouse", prefix + new string('a', 63 - prefix.Length));

        await postgres.Controller.ExecuteAsync(new CreateTableCommand(Table(name)));

        Assert.True(await postgres.Controller.QueryAsync(new ObjectExistsQuery(name, SqlObjectKind.Table)));
    }

    [Fact]
    public async Task NameThatPostgresWouldTruncateIsRejected()
    {
        var name = new SqlObjectName("warehouse", new string('a', 64));

        await Assert.ThrowsAsync<ArgumentException>(
            () => postgres.Controller.ExecuteAsync(new CreateTableCommand(Table(name))));
    }

    [Fact]
    public async Task ColumnNameThatPostgresWouldTruncateIsRejected()
    {
        var name = new SqlObjectName("warehouse", SqlEngineFixture.Unique("t"));
        var table = new SqlTable
        {
            Name = name,
            Columns = [new SqlColumn { Name = new(new string('c', 64)), DataKind = SqlDataKind.Int64 }],
        };

        await Assert.ThrowsAsync<ArgumentException>(
            () => postgres.Controller.ExecuteAsync(new CreateTableCommand(table)));
    }
}
