namespace AbcDw;

/// <summary>Adds rows to a table. Either every row is added or, when one is refused, none is.</summary>
/// <param name="Table">The table to add rows to.</param>
/// <param name="Columns">
/// The columns that values are given for. Every column that does not allow null must be
/// named. A column left out holds null in the new rows.
/// </param>
/// <param name="Rows">
/// The rows to add, from 1 to <see cref="MaxRows"/>. Each row has one value per named column,
/// in the same order, as the .NET type listed for the column's data kind on
/// <see cref="SqlRowSet"/>, or null.
/// </param>
/// <remarks>
/// The command fails with <see cref="ArgumentException"/> when it breaks one of
/// <see cref="SqlRowRules"/>, and with <see cref="InvalidOperationException"/> when the table
/// does not exist. The database refuses a row that repeats a key or the key of a unique index,
/// or that a foreign key does not allow. Use <see cref="UpsertRowsCommand"/> to change the
/// rows that are already there instead.
/// </remarks>
public sealed record InsertRowsCommand(
    SqlObjectName Table,
    IReadOnlyList<SqlColumnName> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows) : ISqlCommand
{
    /// <summary>The most rows one command can add.</summary>
    public const int MaxRows = 1000;
}
