using AbcDb;
using Xunit;

namespace AbcDb.Core.Tests.Sql.Operations;

public sealed class GetRowsQueryTests
{
    private static readonly SqlObjectName Orders = new("warehouse", "orders");

    [Theory]
    [InlineData(1)]
    [InlineData(GetRowsQuery.MaxLimit)]
    public void LimitWithinTheCapIsAccepted(int limit)
    {
        Assert.Equal(limit, new GetRowsQuery(Orders, limit).Limit);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(GetRowsQuery.MaxLimit + 1)]
    public void LimitOutsideTheCapIsRejected(int limit)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GetRowsQuery(Orders, limit));
    }

    [Fact]
    public void CopyCannotRaiseTheLimitPastTheCap()
    {
        var query = new GetRowsQuery(Orders, 10);

        Assert.Throws<ArgumentOutOfRangeException>(() => query with { Limit = GetRowsQuery.MaxLimit + 1 });
    }

    [Fact]
    public void NegativeOffsetIsRejected()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new GetRowsQuery(Orders, 10, offset: -1));
    }

    [Fact]
    public void DefaultsReadEveryColumnFromTheFirstRowWithNoFiltersOrSorts()
    {
        var query = new GetRowsQuery(Orders, 10);

        Assert.Equal(0, query.Offset);
        Assert.Empty(query.Columns);
        Assert.Empty(query.Filters);
        Assert.Empty(query.Sorts);
    }
}
