#nullable enable

using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace AbcDw;


public sealed class DataTransformation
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

    /// <summary>
    ///  Defines the logic which the transformation applies. Results in a materialized view.
    /// </summary>
    public required string ApplyLogic { get; init; }


}
