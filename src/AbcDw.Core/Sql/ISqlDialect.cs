namespace AbcDw;

/// <summary>
/// The few pieces of SQL text that differ between database engines and that code outside the
/// engine needs in order to write a definition, such as the statements of a trigger.
/// </summary>
/// <remarks>
/// The definitions of views, routines, and triggers are written in the engine's own SQL. Code
/// that writes one for any engine keeps to statements every engine understands and takes the
/// parts that differ from here.
/// </remarks>
public interface ISqlDialect
{
    /// <summary>Returns the identifier quoted for use in SQL, after checking that it is safe to use.</summary>
    /// <exception cref="ArgumentException">
    /// The identifier is missing, has unsafe characters, or is longer than the engine allows.
    /// </exception>
    string Quote(string identifier);

    /// <summary>Returns the schema and name, each quoted, joined by a dot.</summary>
    string Quote(SqlObjectName name);

    /// <summary>Returns the column name quoted for use in SQL.</summary>
    string Quote(SqlColumnName name);

    /// <summary>
    /// The expression for the moment it is evaluated, as a <see cref="SqlDataKind.DateTimeOffset"/> value.
    /// </summary>
    string CurrentTimestamp { get; }

    /// <summary>
    /// The expression for the <see cref="SqlContext.User"/> of the command that is running, as
    /// a <see cref="SqlDataKind.String"/> value. Null when the command was given none.
    /// </summary>
    string ContextUser { get; }

    /// <summary>
    /// The expression for the <see cref="SqlContext.Comment"/> of the command that is running,
    /// as a <see cref="SqlDataKind.String"/> value. Null when the command was given none.
    /// </summary>
    string ContextComment { get; }
}
