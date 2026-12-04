#nullable enable

using System.ComponentModel.DataAnnotations;

namespace AbcDw;

/// <summary>An input parameter of a procedure or function.</summary>
public sealed class SqlRoutineParameter
{
    /// <summary>
    /// The parameter name without an engine-specific prefix such as <c>@</c>.
    /// The database provider adds the prefix its engine requires.
    /// </summary>
    [StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    public required string Name { get; init; }

    public required SqlDataKind DataKind { get; init; }
}
