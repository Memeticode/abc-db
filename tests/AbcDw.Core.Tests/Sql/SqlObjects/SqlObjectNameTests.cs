using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Sql.SqlObjects;

public sealed class SqlObjectNameTests
{
    [Fact]
    public void RepeatedLookupsByQualifiedNameUseTheSameEntry()
    {
        var objects = new Dictionary<SqlObjectName, SqlObjectKind>();
        var first = new SqlObjectName("transform", "sales_orders");
        var second = new SqlObjectName("transform", "sales_orders");

        Assert.True(objects.TryAdd(first, SqlObjectKind.View));
        Assert.False(objects.TryAdd(second, SqlObjectKind.View));
        Assert.Single(objects);
        Assert.Equal(SqlObjectKind.View, objects[second]);
    }

    [Theory]
    [InlineData("transform", "sales_orders", "warehouse", "sales_orders")]
    [InlineData("stage_v2", "orders", "stage", "v2_orders")]
    [InlineData("Warehouse", "Orders", "warehouse", "Orders")]
    [InlineData("warehouse", "Orders", "warehouse", "orders")]
    public void DistinctIdentifierPartsProduceDistinctNames(
        string firstSchema, string firstName, string secondSchema, string secondName)
    {
        var first = new SqlObjectName(firstSchema, firstName);
        var second = new SqlObjectName(secondSchema, secondName);

        Assert.NotEqual(first, second);
    }

    [Theory]
    [InlineData("transform", "vInput_sales_orders")]
    [InlineData("_staging", "_orders2")]
    public void SafeIdentifierPartsPassValidation(string schema, string name)
    {
        Assert.Empty(Validate(new SqlObjectName(schema, name)));
    }

    [Theory]
    [InlineData("Sales Data", "orders")]
    [InlineData("warehouse", "sales-orders")]
    [InlineData("warehouse", "Monthly.Orders")]
    [InlineData("warehouse", "Order]\"Line")]
    [InlineData("warehouse", "2024_orders")]
    [InlineData("", "orders")]
    [InlineData("warehouse", "")]
    public void UnsafeIdentifierPartsFailValidation(string schema, string name)
    {
        Assert.NotEmpty(Validate(new SqlObjectName(schema, name)));
    }

    [Fact]
    public void DefaultNameFailsValidation()
    {
        Assert.NotEmpty(Validate(default(SqlObjectName)));
    }

    [Fact]
    public void PartsLongerThanTheMaximumFailValidation()
    {
        var longest = new string('a', SqlIdentifier.MaxLength);
        var tooLong = new string('a', SqlIdentifier.MaxLength + 1);

        Assert.Empty(Validate(new SqlObjectName("warehouse", longest)));
        Assert.NotEmpty(Validate(new SqlObjectName("warehouse", tooLong)));
        Assert.NotEmpty(Validate(new SqlObjectName(tooLong, "orders")));
    }

    private static List<ValidationResult> Validate(SqlObjectName name)
    {
        // Box the struct once: the validator requires the same instance in both arguments.
        object boxed = name;
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(boxed, new ValidationContext(boxed), results, validateAllProperties: true);
        return results;
    }
}
