using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.SqlObjects;

public sealed class SqlTriggerRulesTests
{
    [Fact]
    public void EventsSplitInAFixedOrder()
    {
        Assert.Equal(
            new[] { SqlTriggerEvents.Insert, SqlTriggerEvents.Delete },
            SqlTriggerRules.Split(SqlTriggerEvents.Delete | SqlTriggerEvents.Insert));
        Assert.Empty(SqlTriggerRules.Split(SqlTriggerEvents.None));
    }

    [Fact]
    public void TriggerNamedLikeItsTableIsRejected()
    {
        var table = new SqlObjectName("warehouse", "orders");
        var trigger = new SqlTrigger
        {
            Name = table,
            Table = table,
            Events = SqlTriggerEvents.Insert,
            Definition = "SELECT 1;",
        };

        Assert.Throws<ArgumentException>(() => SqlTriggerRules.Check(trigger));
    }
}
