namespace AbcDw;

/// <summary>Removes the rows of a table that meet the filters.</summary>
/// <param name="Table">The table to remove rows from.</param>
/// <remarks>
/// The command fails with <see cref="ArgumentException"/> when it breaks one of
/// <see cref="SqlRowRules"/>, and with <see cref="InvalidOperationException"/> when the table
/// does not exist. Either every matching row is removed or, when the database refuses one,
/// for example because a foreign key still refers to it, none is.
/// </remarks>
public sealed record DeleteRowsCommand(SqlObjectName Table) : ISqlCommand
{
    /// <summary>
    /// Conditions a row must meet to be removed. A row is removed only when it meets all of them.
    /// Leave empty only together with <see cref="AllRows"/>.
    /// </summary>
    public IReadOnlyList<SqlFilter> Filters { get; init; } = [];

    /// <summary>
    /// True to remove every row of the table. It has to be said outright, so that a command
    /// whose filters were forgotten does not remove the whole table by accident.
    /// </summary>
    public bool AllRows { get; init; }

    /// <summary>
    /// How many rows the command is meant to remove, or null when any number is fine. When the
    /// command would remove a different number of rows, it fails with
    /// <see cref="InvalidOperationException"/> and nothing is changed.
    /// </summary>
    public int? ExpectedRowCount { get; init; }
}
