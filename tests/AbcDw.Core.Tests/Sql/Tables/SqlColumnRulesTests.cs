using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.Tables;

public sealed class SqlColumnRulesTests
{
    private static readonly SqlObjectName Events = new("warehouse", "events");

    private static SqlColumn Generated(string name, SqlDataKind kind = SqlDataKind.Int64) =>
        new() { Name = new(name), DataKind = kind, IsGenerated = true };

    private static SqlTable Table(params SqlColumn[] columns) => new() { Name = Events, Columns = columns };

    [Theory]
    [InlineData(SqlDataKind.Int16)]
    [InlineData(SqlDataKind.Int32)]
    [InlineData(SqlDataKind.Int64)]
    public void OneGeneratedColumnOfWholeNumbersIsAccepted(SqlDataKind kind)
    {
        SqlColumnRules.Check(Table(
            Generated("event_id", kind),
            new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }));
    }

    [Fact]
    public void TableWithNoGeneratedColumnIsAccepted()
    {
        SqlColumnRules.Check(Table(new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }));
    }

    [Theory]
    [InlineData(SqlDataKind.String)]
    [InlineData(SqlDataKind.Decimal)]
    [InlineData(SqlDataKind.Uuid)]
    [InlineData(SqlDataKind.DateTimeOffset)]
    public void GeneratedColumnThatDoesNotHoldWholeNumbersIsRejected(SqlDataKind kind)
    {
        var error = Assert.Throws<ArgumentException>(() => SqlColumnRules.Check(Table(Generated("event_id", kind))));

        Assert.Contains("event_id", error.Message);
    }

    [Fact]
    public void SecondGeneratedColumnIsRejected()
    {
        Assert.Throws<ArgumentException>(() => SqlColumnRules.Check(Table(Generated("event_id"), Generated("sequence"))));
    }

    [Fact]
    public void GeneratedColumnCannotBeAddedLater()
    {
        SqlColumnRules.CheckAdded(Events, [new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String }]);

        Assert.Throws<ArgumentException>(() => SqlColumnRules.CheckAdded(Events, [Generated("sequence")]));
    }

    [Fact]
    public void RowsCannotGiveAGeneratedColumnAValueAndNeedNotNameIt()
    {
        var table = new SqlTable
        {
            Name = Events,
            Columns =
            [
                new SqlColumn { Name = new("event_id"), DataKind = SqlDataKind.Int64, IsNullable = false, IsGenerated = true },
                new SqlColumn { Name = new("label"), DataKind = SqlDataKind.String },
            ],
            KeyColumns = [new("event_id")],
        };
        SqlColumnName[] both = [new("event_id"), new("label")];

        Assert.Single(SqlRowRules.CheckInsert(table, [new("label")], [["first"]]));
        Assert.Throws<ArgumentException>(() => SqlRowRules.CheckInsert(table, both, [[1L, "first"]]));
        Assert.Throws<ArgumentException>(
            () => SqlRowRules.CheckUpdate(table, [new SqlColumnValue(new("event_id"), 1L)]));

        // The key of a new row is not known beforehand, so rows cannot be matched on it.
        Assert.Throws<ArgumentException>(() => SqlRowRules.CheckUpsert(table, [new("label")], [["first"]]));
        Assert.Throws<ArgumentException>(() => SqlRowRules.CheckUpsert(table, both, [[1L, "first"]]));
    }
}
