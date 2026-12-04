using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.ForeignKeys;

public sealed class SqlForeignKeyRulesTests
{
    private static readonly SqlObjectName Target = new("warehouse", "target");

    private static SqlTable Table(string name, int columns, params SqlForeignKey[] foreignKeys) => new()
    {
        Name = new SqlObjectName("warehouse", name),
        Columns = Enumerable.Range(0, columns)
            .Select(i => new SqlColumn { Name = new($"c{i}"), DataKind = SqlDataKind.Int32 })
            .ToArray(),
        ForeignKeys = foreignKeys,
    };

    private static SqlForeignKey ForeignKey(int columns) => new()
    {
        Name = "fk_wide",
        Columns = Enumerable.Range(0, columns).Select(i => new SqlColumnName($"c{i}")).ToArray(),
        ReferencedTable = Target,
        ReferencedColumns = Enumerable.Range(0, columns).Select(i => new SqlColumnName($"c{i}")).ToArray(),
    };

    [Fact]
    public void TableWithoutForeignKeysPasses()
    {
        SqlForeignKeyRules.Check(Table("source", 3));
    }

    [Fact]
    public void ForeignKeyWithTheMostColumnsAllowedPasses()
    {
        var foreignKey = ForeignKey(SqlForeignKeyRules.MaxColumns);
        var table = Table("source", 20, foreignKey);

        SqlForeignKeyRules.Check(table);
        SqlForeignKeyRules.CheckReference(table, foreignKey, Table("target", 20));
    }

    [Fact]
    public void ForeignKeyWithOneColumnTooManyIsRejected()
    {
        var table = Table("source", 20, ForeignKey(SqlForeignKeyRules.MaxColumns + 1));

        var error = Assert.Throws<ArgumentException>(() => SqlForeignKeyRules.Check(table));
        Assert.Contains("at most 16", error.Message);
    }

    [Fact]
    public void ReferenceToAColumnOfAnotherKindIsRejectedAndNamesBothColumns()
    {
        var foreignKey = ForeignKey(1);
        var referenced = new SqlTable
        {
            Name = Target,
            Columns = [new SqlColumn { Name = new("c0"), DataKind = SqlDataKind.Int64 }],
        };

        var error = Assert.Throws<ArgumentException>(
            () => SqlForeignKeyRules.CheckReference(Table("source", 1, foreignKey), foreignKey, referenced));
        Assert.Contains("fk_wide", error.Message);
        Assert.Contains("Int32", error.Message);
        Assert.Contains("Int64", error.Message);
        Assert.Contains("warehouse.target", error.Message);
    }

    [Fact]
    public void ReferenceToAMissingColumnIsRejected()
    {
        var foreignKey = ForeignKey(2);

        var error = Assert.Throws<ArgumentException>(
            () => SqlForeignKeyRules.CheckReference(Table("source", 2, foreignKey), foreignKey, Table("target", 1)));
        Assert.Contains("'c1'", error.Message);
    }

    private static SqlTable Cascading(string name, params string[] parents) => new()
    {
        Name = new SqlObjectName("warehouse", name),
        Columns = [new SqlColumn { Name = new("c0"), DataKind = SqlDataKind.Int32 }],
        ForeignKeys = parents
            .Select(parent => new SqlForeignKey
            {
                Name = $"fk_{name}_{parent}",
                Columns = [new("c0")],
                ReferencedTable = new SqlObjectName("warehouse", parent),
                ReferencedColumns = [new("c0")],
                OnDelete = SqlForeignKeyAction.Cascade,
            })
            .ToArray(),
    };

    private static Func<SqlObjectName, Task<SqlTable?>> Database(params SqlTable[] tables) =>
        name => Task.FromResult(tables.SingleOrDefault(table => table.Name == name));

    [Fact]
    public void CascadeFromATableToItselfIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SqlForeignKeyRules.Check(Cascading("loop", "loop")));
    }

    [Fact]
    public async Task ChainOfCascadesPasses()
    {
        var database = Database(Cascading("top"), Cascading("middle", "top"));

        await SqlForeignKeyRules.CheckCascadePathsAsync(Cascading("bottom", "middle"), database);
    }

    [Fact]
    public async Task CascadesFromTablesThatDoNotExistYetPass()
    {
        await SqlForeignKeyRules.CheckCascadePathsAsync(Cascading("bottom", "left", "right"), Database());
    }

    [Fact]
    public async Task TwoRoutesToOneTableAreRejectedAndTheErrorNamesBothForeignKeysAndTheTable()
    {
        var database = Database(Cascading("top"), Cascading("left", "top"), Cascading("right", "top"));

        var error = await Assert.ThrowsAsync<ArgumentException>(
            () => SqlForeignKeyRules.CheckCascadePathsAsync(Cascading("bottom", "left", "right"), database));
        Assert.Contains("fk_bottom_left", error.Message);
        Assert.Contains("fk_bottom_right", error.Message);
        Assert.Contains("warehouse.top", error.Message);
    }

    [Fact]
    public async Task DirectRouteAndRouteThroughAnotherTableAreRejected()
    {
        var database = Database(Cascading("top"), Cascading("middle", "top"));

        await Assert.ThrowsAsync<ArgumentException>(
            () => SqlForeignKeyRules.CheckCascadePathsAsync(Cascading("bottom", "top", "middle"), database));
    }

    [Fact]
    public async Task RoutesThatDoNotCascadeAreNotCounted()
    {
        var plain = new SqlForeignKey
        {
            Name = "fk_plain",
            Columns = [new("c0")],
            ReferencedTable = new SqlObjectName("warehouse", "top"),
            ReferencedColumns = [new("c0")],
        };
        var bottom = Cascading("bottom", "top");
        var table = new SqlTable
        {
            Name = bottom.Name,
            Columns = bottom.Columns,
            ForeignKeys = [.. bottom.ForeignKeys, plain],
        };

        await SqlForeignKeyRules.CheckCascadePathsAsync(table, Database(Cascading("top")));
    }
}
