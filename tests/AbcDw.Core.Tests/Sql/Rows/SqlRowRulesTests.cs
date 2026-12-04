using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.Rows;

public sealed class SqlRowRulesTests
{
    private static readonly SqlTable Table = new()
    {
        Name = new SqlObjectName("warehouse", "countries"),
        Columns =
        [
            new SqlColumn { Name = new("code"), DataKind = SqlDataKind.String, IsNullable = false },
            new SqlColumn { Name = new("population"), DataKind = SqlDataKind.Int64 },
            new SqlColumn { Name = new("flag"), DataKind = SqlDataKind.Binary },
            new SqlColumn { Name = new("founded"), DataKind = SqlDataKind.DateTimeOffset },
            new SqlColumn { Name = new("details"), DataKind = SqlDataKind.JSON },
        ],
        KeyColumns = [new("code")],
    };

    private static SqlColumn Column(string name) => Table.Columns.Single(column => column.Name.Name == name);

    private static SqlColumnName[] Names(params string[] columns) =>
        columns.Select(column => new SqlColumnName(column)).ToArray();

    [Fact]
    public void ValueIsConvertedToTheTypeOfItsColumn()
    {
        Assert.Equal(7L, SqlRowRules.CheckValue(7, Column("population")));
        Assert.IsType<long>(SqlRowRules.CheckValue((short)7, Column("population")));
        Assert.Null(SqlRowRules.CheckValue(null, Column("population")));
    }

    [Fact]
    public void InstantIsStoredInUtc()
    {
        var local = new DateTimeOffset(2026, 1, 5, 12, 0, 0, TimeSpan.FromHours(2));

        var stored = Assert.IsType<DateTimeOffset>(SqlRowRules.CheckValue(local, Column("founded")));

        Assert.Equal(TimeSpan.Zero, stored.Offset);
        Assert.Equal(local, stored);
    }

    [Fact]
    public void BinaryAndJsonValuesCanBeStoredButNotCompared()
    {
        var bytes = new byte[] { 1, 2 };

        Assert.Same(bytes, SqlRowRules.CheckValue(bytes, Column("flag")));
        Assert.Equal("{}", SqlRowRules.CheckValue("{}", Column("details")));
        Assert.Throws<ArgumentException>(() => SqlRowRules.CheckFilter(
            new SqlFilter(new("flag"), SqlFilterOperator.Equal, bytes), Column("flag")));
    }

    [Fact]
    public void NullForAColumnThatDoesNotAllowItIsRejectedAndTheErrorNamesTheColumn()
    {
        var error = Assert.Throws<ArgumentException>(() => SqlRowRules.CheckValue(null, Column("code")));

        Assert.Contains("code", error.Message);
    }

    [Fact]
    public void ValueOfTheWrongTypeIsRejectedAndTheErrorSaysWhatTheColumnHolds()
    {
        var error = Assert.Throws<ArgumentException>(() => SqlRowRules.CheckValue("many", Column("population")));

        Assert.Contains("population", error.Message);
        Assert.Contains("Int64", error.Message);
        Assert.Contains("stored in", error.Message);
    }

    [Fact]
    public void InsertReturnsTheRowsWithConvertedValues()
    {
        var rows = SqlRowRules.CheckInsert(Table, Names("code", "population"), [["NL", 18], ["BE", null]]);

        Assert.Equal(new object?[] { "NL", 18L }, rows[0]);
        Assert.Equal(new object?[] { "BE", null }, rows[1]);
    }

    [Fact]
    public void InsertErrorNamesTheRowAtFault()
    {
        var error = Assert.Throws<ArgumentException>(
            () => SqlRowRules.CheckInsert(Table, Names("code", "population"), [["NL", 18], ["BE"]]));

        Assert.Contains("Row 2", error.Message);
    }

    [Fact]
    public void InsertThatLeavesOutARequiredColumnIsRejectedAndTheErrorNamesIt()
    {
        var error = Assert.Throws<ArgumentException>(
            () => SqlRowRules.CheckInsert(Table, Names("population"), [[18]]));

        Assert.Contains("code", error.Message);
    }

    [Fact]
    public void UpsertRejectsRowsWithTheSameKeyWhateverTheirOtherValues()
    {
        var error = Assert.Throws<ArgumentException>(
            () => SqlRowRules.CheckUpsert(Table, Names("population", "code"), [[1, "NL"], [2, "BE"], [3, "NL"]]));

        Assert.Contains("Row 3", error.Message);
    }

    [Fact]
    public void UpsertTellsKeysApartThatDifferOnlyInCase()
    {
        SqlRowRules.CheckUpsert(Table, Names("code"), [["NL"], ["nl"]]);
    }

    [Fact]
    public void UpdateReturnsTheValuesConverted()
    {
        var values = SqlRowRules.CheckUpdate(Table, [new SqlColumnValue(new("population"), 5)]);

        Assert.Equal(5L, Assert.Single(values).Value);
    }

    [Theory]
    [InlineData(0, false, null)]
    [InlineData(1, true, null)]
    [InlineData(1, false, -1)]
    public void TargetThatIsUnclearOrImpossibleIsRejected(int filters, bool allRows, int? expected)
    {
        var list = Enumerable.Repeat(new SqlFilter(new("code"), SqlFilterOperator.Equal, "NL"), filters).ToArray();

        Assert.Throws<ArgumentException>(() => SqlRowRules.CheckTarget(list, allRows, expected));
    }

    [Theory]
    [InlineData(1, false, null)]
    [InlineData(0, true, 0)]
    [InlineData(2, false, 5)]
    public void ClearTargetPasses(int filters, bool allRows, int? expected)
    {
        var list = Enumerable.Repeat(new SqlFilter(new("code"), SqlFilterOperator.Equal, "NL"), filters).ToArray();

        SqlRowRules.CheckTarget(list, allRows, expected);
    }
}
