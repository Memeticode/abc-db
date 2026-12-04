#nullable enable

using System.ComponentModel.DataAnnotations;

namespace AbcDw;

/// <summary>The schema and local name of a warehouse SQL object.</summary>
/// <param name="Schema">
/// The schema identifier as authored. It must be 1 to 128 characters, start with a letter
/// or underscore, and contain only ASCII letters, digits, and underscores.
/// </param>
/// <param name="Name">
/// The object identifier as authored. It must be 1 to 128 characters, start with a letter
/// or underscore, and contain only ASCII letters, digits, and underscores.
/// </param>
/// <remarks>
/// Value equality compares both strings using ordinal, case-sensitive comparison.
/// The database provider handles identifier quoting and database-specific name resolution.
/// </remarks>
public readonly record struct SqlObjectName(
    [property: Required]
    [property: StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [property: RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    string Schema,
    [property: Required]
    [property: StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [property: RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    string Name);
