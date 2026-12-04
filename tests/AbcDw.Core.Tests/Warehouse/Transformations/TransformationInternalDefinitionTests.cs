using System.ComponentModel.DataAnnotations;
using AbcDw;
using Xunit;

namespace AbcDw.Core.Tests.Warehouse.Transformations;

public sealed class TransformationInternalDefinitionTests
{
    [Fact]
    public void IdAtTheMaximumLengthPassesValidation()
    {
        Assert.Empty(Validate(new string('a', DataTransformationInternalDefinition.MaxIdLength)));
    }

    [Theory]
    [InlineData(DataTransformationInternalDefinition.MaxIdLength + 1)]
    [InlineData(109)]
    public void IdLongerThanTheMaximumFailsValidation(int length)
    {
        Assert.NotEmpty(Validate(new string('a', length)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("sales-orders")]
    [InlineData("1st_orders")]
    public void UnsafeIdFailsValidation(string id)
    {
        Assert.NotEmpty(Validate(id));
    }

    [Fact]
    public void LongestGeneratedObjectNameFitsThePostgresLimit()
    {
        var definition = Definition(new string('a', DataTransformationInternalDefinition.MaxIdLength));

        var names = new[]
        {
            definition.InputView, definition.LoadProcedure, definition.CreateProcedure,
            definition.DeleteProcedure, definition.OutputTable, definition.ValidateFunction,
        };

        Assert.All(names, name => Assert.True(name.Name.Length <= 63, $"{name.Name} is too long."));
    }

    private static DataTransformationInternalDefinition Definition(string id) => new()
    {
        Id = id,
        IdColumns = [new SqlColumnName("order_id")],
    };

    private static List<ValidationResult> Validate(string id)
    {
        var definition = Definition(id);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(
            definition, new ValidationContext(definition), results, validateAllProperties: true);
        return results;
    }
}
