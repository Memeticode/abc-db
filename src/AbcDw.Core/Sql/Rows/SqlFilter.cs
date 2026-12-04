namespace AbcDw;

/// <summary>A condition on one column that a row must meet to be returned.</summary>
/// <param name="Column">The column to test.</param>
/// <param name="Operator">How the column is compared to the value.</param>
/// <param name="Value">
/// The value to compare with, as the .NET type listed for the column's data kind on
/// <see cref="SqlRowSet"/>. Any integer type is accepted for an integer column, and any
/// number for a floating-point or decimal column. Leave null for
/// <see cref="SqlFilterOperator.IsNull"/> and <see cref="SqlFilterOperator.IsNotNull"/>.
/// </param>
/// <remarks>
/// Boolean and UUID columns support equality and null checks only.
/// JSON and binary columns support null checks only.
/// <see cref="SqlFilterOperator.Contains"/> and <see cref="SqlFilterOperator.StartsWith"/> need a string column.
/// </remarks>
public sealed record SqlFilter(SqlColumnName Column, SqlFilterOperator Operator, object? Value = null);
