namespace AbcDw;

/// <summary>Stores new values in some columns of the rows of a table that meet the filters.</summary>
/// <param name="Table">The table to change.</param>
/// <param name="Values">The columns to set and the value each gets, the same in every row. At least one is needed.</param>
/// <remarks>
/// The command fails with <see cref="ArgumentException"/> when it breaks one of
/// <see cref="SqlRowRules"/>, and with <see cref="InvalidOperationException"/> when the table
/// does not exist. Either every matching row is changed or, when the database refuses one, none is.
/// </remarks>
public sealed record UpdateRowsCommand(SqlObjectName Table, IReadOnlyList<SqlColumnValue> Values) : ISqlCommand
{
    /// <summary>
    /// Conditions a row must meet to be changed. A row is changed only when it meets all of them.
    /// Leave empty only together with <see cref="AllRows"/>.
    /// </summary>
    public IReadOnlyList<SqlFilter> Filters { get; init; } = [];

    /// <summary>
    /// True to change every row of the table. It has to be said outright, so that a command
    /// whose filters were forgotten does not change the whole table by accident.
    /// </summary>
    public bool AllRows { get; init; }

    /// <summary>
    /// How many rows the command is meant to change, or null when any number is fine. When the
    /// command would change a different number of rows, it fails with
    /// <see cref="InvalidOperationException"/> and nothing is changed.
    /// </summary>
    public int? ExpectedRowCount { get; init; }
}
