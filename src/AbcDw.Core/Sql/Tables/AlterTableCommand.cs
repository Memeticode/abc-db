namespace AbcDw;

/// <summary>
/// Adds columns to an existing table, drops columns from it, or both. All the changes are
/// applied together: if any of them fails, the table is left as it was.
/// </summary>
/// <param name="Table">The table to change.</param>
/// <remarks>
/// The command fails with <see cref="InvalidOperationException"/> when the table does not exist,
/// a column to add is already there, a column to drop is missing, or a column to drop is part
/// of the table's key, one of its indexes, or one of its foreign keys. Drop the index or
/// foreign key first, with <see cref="DropIndexCommand"/> or <see cref="DropForeignKeyCommand"/>. Use <see cref="SqlColumnDiff"/> to work out which columns to add and drop.
/// </remarks>
public sealed record AlterTableCommand(SqlObjectName Table) : ISqlCommand
{
    /// <summary>
    /// Columns to add, in order, after the table's existing columns. An added column always
    /// allows null, whatever its <see cref="SqlColumn.IsNullable"/> says, because the rows
    /// already in the table have no value for it.
    /// </summary>
    public IReadOnlyList<SqlColumn> AddColumns { get; init; } = [];

    /// <summary>Columns to drop, along with the data they hold.</summary>
    public IReadOnlyList<SqlColumnName> DropColumns { get; init; } = [];
}
