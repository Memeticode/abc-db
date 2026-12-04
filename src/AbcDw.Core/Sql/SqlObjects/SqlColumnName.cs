#nullable enable

using System.ComponentModel.DataAnnotations;

namespace AbcDw;

/// <summary>The name of a column in a SQL table or view.</summary>
/// <param name="Name">
/// The column identifier as authored. It must be 1 to 128 characters, start with a letter
/// or underscore, and contain only ASCII letters, digits, and underscores.
/// </param>
/// <remarks>
/// Value equality compares the string using ordinal, case-sensitive comparison.
/// The database provider handles identifier quoting and database-specific name resolution.
/// </remarks>
public readonly record struct SqlColumnName(
    [property: Required]
    [property: StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [property: RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    string Name);
