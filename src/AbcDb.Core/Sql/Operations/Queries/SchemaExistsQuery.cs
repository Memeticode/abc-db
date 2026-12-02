using System.ComponentModel.DataAnnotations;

namespace AbcDb;

/// <summary>Asks whether a schema exists under the given name.</summary>
/// <param name="Schema">
/// The schema identifier as authored. It must be 1 to 128 characters, start with a letter
/// or underscore, and contain only ASCII letters, digits, and underscores.
/// </param>
public sealed record SchemaExistsQuery(
    [property: Required]
    [property: StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [property: RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    string Schema) : ISqlQuery<bool>;
