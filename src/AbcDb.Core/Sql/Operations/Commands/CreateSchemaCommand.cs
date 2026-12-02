using System.ComponentModel.DataAnnotations;

namespace AbcDb;

/// <summary>Creates a schema. Does nothing when the schema already exists.</summary>
/// <param name="Schema">
/// The schema identifier as authored. It must be 1 to 128 characters, start with a letter
/// or underscore, and contain only ASCII letters, digits, and underscores.
/// </param>
public sealed record CreateSchemaCommand(
    [property: Required]
    [property: StringLength(SqlIdentifier.MaxLength, MinimumLength = 1)]
    [property: RegularExpression(SqlIdentifier.Pattern, ErrorMessage = SqlIdentifier.PatternErrorMessage)]
    string Schema) : ISqlCommand;
