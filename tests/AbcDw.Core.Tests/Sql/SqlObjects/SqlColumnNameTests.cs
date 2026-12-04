using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.SqlObjects;

public sealed class SqlColumnNameTests
{
    [Fact]
    public void NamesCompareByOrdinalCaseSensitiveValue()
    {
        Assert.Equal(new SqlColumnName("order_id"), new SqlColumnName("order_id"));
        Assert.NotEqual(new SqlColumnName("order_id"), new SqlColumnName("Order_Id"));
    }

    [Theory]
    [InlineData("order_id")]
    [InlineData("_row2")]
    [InlineData("OrderId")]
    public void SafeNamesPassValidation(string name)
    {
        Assert.Empty(Validate(new SqlColumnName(name)));
    }

    [Theory]
    [InlineData("Order ID")]
    [InlineData("order-id")]
    [InlineData("order.id")]
    [InlineData("1st_order")]
    [InlineData("")]
    public void UnsafeNamesFailValidation(string name)
    {
        Assert.NotEmpty(Validate(new SqlColumnName(name)));
    }

    [Fact]
    public void DefaultNameFailsValidation()
    {
        Assert.NotEmpty(Validate(default(SqlColumnName)));
    }

    [Fact]
    public void NamesLongerThanTheMaximumFailValidation()
    {
        Assert.Empty(Validate(new SqlColumnName(new string('a', SqlIdentifier.MaxLength))));
        Assert.NotEmpty(Validate(new SqlColumnName(new string('a', SqlIdentifier.MaxLength + 1))));
    }

    private static List<ValidationResult> Validate(SqlColumnName name)
    {
        // Box the struct once: the validator requires the same instance in both arguments.
        object boxed = name;
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(boxed, new ValidationContext(boxed), results, validateAllProperties: true);
        return results;
    }
}
