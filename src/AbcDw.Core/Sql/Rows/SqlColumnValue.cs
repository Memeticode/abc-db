namespace AbcDw;

/// <summary>A value to store in one column.</summary>
/// <param name="Column">The column to set.</param>
/// <param name="Value">
/// The new value, as the .NET type listed for the column's data kind on <see cref="SqlRowSet"/>,
/// or null. Any integer type is accepted for an integer column, and any number for a
/// floating-point or decimal column.
/// </param>
public sealed record SqlColumnValue(SqlColumnName Column, object? Value);
