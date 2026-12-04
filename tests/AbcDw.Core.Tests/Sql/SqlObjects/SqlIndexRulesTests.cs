using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.SqlObjects;

public sealed class SqlIndexRulesTests
{
    private static SqlTable Table(int columns, params SqlIndex[] indexes) => new()
    {
        Name = new SqlObjectName("warehouse", "wide"),
        Columns = Enumerable.Range(0, columns)
            .Select(i => new SqlColumn { Name = new($"c{i}"), DataKind = SqlDataKind.Int32 })
            .ToArray(),
        Indexes = indexes,
    };

    private static SqlIndex Index(int keyColumns, int includedColumns) => new()
    {
        Name = "ix_wide",
        KeyColumns = Enumerable.Range(0, keyColumns).Select(i => new SqlSort(new($"c{i}"))).ToArray(),
        IncludedColumns = Enumerable.Range(keyColumns, includedColumns)
            .Select(i => new SqlColumnName($"c{i}"))
            .ToArray(),
    };

    [Fact]
    public void TableWithoutIndexesPasses()
    {
        SqlIndexRules.Check(Table(3));
    }

    [Fact]
    public void IndexWithTheMostColumnsAllowedPasses()
    {
        SqlIndexRules.Check(Table(40, Index(keyColumns: 20, includedColumns: SqlIndexRules.MaxColumns - 20)));
    }

    [Fact]
    public void IndexWithOneColumnTooManyIsRejected()
    {
        var table = Table(40, Index(keyColumns: 20, includedColumns: SqlIndexRules.MaxColumns - 19));

        var error = Assert.Throws<ArgumentException>(() => SqlIndexRules.Check(table));
        Assert.Contains("at most 32", error.Message);
    }

    [Fact]
    public void ErrorNamesTheIndexTheTableAndTheColumn()
    {
        var table = Table(2, new SqlIndex { Name = "ix_missing", KeyColumns = [new SqlSort(new("nope"))] });

        var error = Assert.Throws<ArgumentException>(() => SqlIndexRules.Check(table));
        Assert.Contains("ix_missing", error.Message);
        Assert.Contains("warehouse.wide", error.Message);
        Assert.Contains("nope", error.Message);
    }
}
