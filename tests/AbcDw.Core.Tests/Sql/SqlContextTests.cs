using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql;

public sealed class SqlContextTests
{
    [Fact]
    public void ContextWithNothingSetIsEmpty()
    {
        Assert.True(new SqlContext().IsEmpty);
        Assert.False(new SqlContext { User = "ada" }.IsEmpty);
        Assert.False(new SqlContext { Comment = "Why" }.IsEmpty);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\t\n")]
    public void BlankTextCountsAsNotGiven(string blank)
    {
        var context = new SqlContext { User = blank, Comment = blank };

        Assert.Null(context.User);
        Assert.Null(context.Comment);
        Assert.True(context.IsEmpty);
    }

    [Fact]
    public void TextIsKeptAsGiven()
    {
        var context = new SqlContext { User = " ada ", Comment = "Line one\nLine two" };

        Assert.Equal(" ada ", context.User);
        Assert.Equal("Line one\nLine two", context.Comment);
    }

    [Fact]
    public void LongestTextIsAcceptedAndLongerIsRejected()
    {
        _ = new SqlContext
        {
            User = new string('u', SqlContext.MaxUserLength),
            Comment = new string('c', SqlContext.MaxCommentLength),
        };

        Assert.Throws<ArgumentException>(() => new SqlContext { User = new string('u', SqlContext.MaxUserLength + 1) });
        Assert.Throws<ArgumentException>(
            () => new SqlContext { Comment = new string('c', SqlContext.MaxCommentLength + 1) });
    }

    [Fact]
    public void ContextsWithTheSameTextAreEqual()
    {
        Assert.Equal(new SqlContext { User = "ada", Comment = "Why" }, new SqlContext { User = "ada", Comment = "Why" });
        Assert.NotEqual(new SqlContext { User = "ada" }, new SqlContext { User = "grace" });
    }
}
