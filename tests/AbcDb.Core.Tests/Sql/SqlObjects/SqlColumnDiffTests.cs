using AbcDb;
using Xunit;

namespace AbcDb.Core.Tests.Sql.SqlObjects;

public sealed class SqlColumnDiffTests
{
    private static SqlColumn Column(string name, SqlDataKind kind, bool isNullable = true) =>
        new() { Name = new SqlColumnName(name), DataKind = kind, IsNullable = isNullable };

    private static string[] Names(IEnumerable<SqlColumn> columns) =>
        columns.Select(column => column.Name.Name).ToArray();

    [Fact]
    public void IdenticalColumnsHaveNoDifferences()
    {
        var columns = new[] { Column("order_id", SqlDataKind.Int64), Column("amount", SqlDataKind.Decimal) };

        var diff = SqlColumnDiff.Between(columns, columns);

        Assert.True(diff.IsEmpty);
    }

    [Fact]
    public void ColumnsOnlyInDesiredAreAddedInDesiredOrder()
    {
        var current = new[] { Column("order_id", SqlDataKind.Int64) };
        var desired = new[]
        {
            Column("region", SqlDataKind.String),
            Column("order_id", SqlDataKind.Int64),
            Column("amount", SqlDataKind.Decimal),
        };

        var diff = SqlColumnDiff.Between(current, desired);

        Assert.Equal(new[] { "region", "amount" }, Names(diff.Added));
        Assert.Empty(diff.Removed);
        Assert.Empty(diff.Changed);
        Assert.False(diff.IsEmpty);
    }

    [Fact]
    public void ColumnsOnlyInCurrentAreRemovedInCurrentOrder()
    {
        var current = new[]
        {
            Column("order_id", SqlDataKind.Int64),
            Column("customer", SqlDataKind.String),
            Column("note", SqlDataKind.String),
        };
        var desired = new[] { Column("order_id", SqlDataKind.Int64) };

        var diff = SqlColumnDiff.Between(current, desired);

        Assert.Equal(new[] { "customer", "note" }, Names(diff.Removed));
        Assert.Empty(diff.Added);
    }

    [Fact]
    public void ColumnWithADifferentDataKindIsReportedAsChangedNotAddedOrRemoved()
    {
        var current = new[] { Column("amount", SqlDataKind.Int32) };
        var desired = new[] { Column("amount", SqlDataKind.Decimal) };

        var diff = SqlColumnDiff.Between(current, desired);

        Assert.Empty(diff.Added);
        Assert.Empty(diff.Removed);
        Assert.Equal(
            new[] { new SqlColumnKindChange(new SqlColumnName("amount"), SqlDataKind.Int32, SqlDataKind.Decimal) },
            diff.Changed);
        Assert.False(diff.IsEmpty);
    }

    [Fact]
    public void OrderAndNullabilityAreNotCompared()
    {
        var current = new[]
        {
            Column("order_id", SqlDataKind.Int64, isNullable: false),
            Column("amount", SqlDataKind.Decimal),
        };
        var desired = new[]
        {
            Column("amount", SqlDataKind.Decimal, isNullable: false),
            Column("order_id", SqlDataKind.Int64),
        };

        Assert.True(SqlColumnDiff.Between(current, desired).IsEmpty);
    }

    [Fact]
    public void NamesThatDifferOnlyByCaseAreDifferentColumns()
    {
        var current = new[] { Column("Amount", SqlDataKind.Decimal) };
        var desired = new[] { Column("amount", SqlDataKind.Decimal) };

        var diff = SqlColumnDiff.Between(current, desired);

        Assert.Equal(new[] { "amount" }, Names(diff.Added));
        Assert.Equal(new[] { "Amount" }, Names(diff.Removed));
    }
}
