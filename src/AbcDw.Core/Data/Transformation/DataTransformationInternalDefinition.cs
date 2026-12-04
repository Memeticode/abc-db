#nullable enable

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace AbcDw;


public sealed class DataTransformationInternalDefinition
{
    /// <summary>
    /// The longest transformation ID allowed. PostgreSQL limits object names to 63 characters,
    /// and the longest generated name adds the 12-character prefix <c>fn_validate_</c>.
    /// </summary>
    public const int MaxIdLength = 51;

    /// <summary>
    /// A stable ID that is also used to name the transformation's SQL objects.
    /// It must be at most 51 characters, start with a letter or underscore,
    /// and contain only ASCII letters, digits, and underscores.
    /// </summary>
    [StringLength(MaxIdLength, MinimumLength = 1)]
    [RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    public required string Id { get; init; }

    public string? Name { get; init; }
    public string Label => Name ?? Id;

    /// <summary>
    /// The input view columns that uniquely identify a row. The generated load
    /// procedure merges the view into the output table by matching on this column.
    /// </summary>
    public required IReadOnlyList<SqlColumnName> IdColumns { get; init; }

    /// <summary>Whether the transformation uses default load procedure.</summary>
    public bool UseDefaultLoadProcedure { get; init; } = true;
    /// <summary>Whether the transformation uses default create procedure.</summary>
    public bool UseDefaultCreateProcedure { get; init; } = true;
    /// <summary>Whether the transformation uses default delete procedure.</summary>
    public bool UseDefaultDeleteProcedure { get; init; } = true;

    /// <summary>The view which defines the transformation logic.</summary>
    public SqlObjectName InputView => new("transform", $"v_input_{Id}");   
    /// <summary>The procedure which populates the warehouse table from the view.</summary>
    public SqlObjectName LoadProcedure => new("transform", $"up_load_{Id}");
    /// <summary>The procedure which creates the warehouse table.</summary>
    public SqlObjectName CreateProcedure => new("transform", $"up_create_{Id}");
    /// <summary>The procedure which deletes the warehouse table.</summary>
    public SqlObjectName DeleteProcedure => new("transform", $"up_delete_{Id}");

    /// <summary>The warehouse table which materializes the input view.</summary>
    public SqlObjectName OutputTable => new("warehouse", Id);
    /// <summary>The function which validates the warehouse table.</summary>
    public SqlObjectName ValidateFunction => new("warehouse", $"fn_validate_{Id}");


    // /// <summary>Transformations this transformation depends on to update.</summary>
    // public IReadOnlyList<string> DependsOn { get; }
    // /// <summary>Transformations which depend on this transformation.</summary>
    // public IReadOnlyList<string> DependedOnBy { get; }

}
