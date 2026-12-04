namespace AbcDw;

/// <summary>
/// Adds rows to a table, or changes the rows that are already there. A row whose key matches
/// an existing row replaces that row's values in the named columns; any other row is added.
/// Either every row is applied or, when one is refused, none is.
/// </summary>
/// <param name="Table">The table to change. It must have a key.</param>
/// <param name="Columns">
/// The columns that values are given for. Every key column, and every column that does not
/// allow null, must be named. A column left out keeps its value in a row that is changed and
/// holds null in a row that is added.
/// </param>
/// <param name="Rows">
/// The rows to apply, from 1 to <see cref="InsertRowsCommand.MaxRows"/>, in the form
/// <see cref="InsertRowsCommand"/> takes them. No two rows can have the same key.
/// </param>
/// <remarks>
/// The command fails with <see cref="ArgumentException"/> when it breaks one of
/// <see cref="SqlRowRules"/>, and with <see cref="InvalidOperationException"/> when the table
/// does not exist. When only key columns are named, rows that are already there are left as they are.
/// </remarks>
public sealed record UpsertRowsCommand(
    SqlObjectName Table,
    IReadOnlyList<SqlColumnName> Columns,
    IReadOnlyList<IReadOnlyList<object?>> Rows) : ISqlCommand;
