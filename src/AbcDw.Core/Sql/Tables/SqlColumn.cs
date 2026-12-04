#nullable enable

namespace AbcDw;

/// <summary>A column of a table, a view, or a function's result set.</summary>
public sealed class SqlColumn
{
    public required SqlColumnName Name { get; init; }
    public required SqlDataKind DataKind { get; init; }
    public bool IsNullable { get; init; } = true;

    /// <summary>
    /// True when the database fills the column in: each row added to the table gets a whole
    /// number larger than the one before it. Only a column of a table can be generated.
    /// </summary>
    /// <remarks>
    /// <para>
    /// A generated column holds <see cref="SqlDataKind.Int16"/>, <see cref="SqlDataKind.Int32"/>,
    /// or <see cref="SqlDataKind.Int64"/> values and never allows null, whatever
    /// <see cref="IsNullable"/> says. A table can have one. No command can give it a value or
    /// change it, and <see cref="AlterTableCommand"/> cannot add one to an existing table.
    /// <see cref="SqlColumnRules"/> checks this.
    /// </para>
    /// <para>
    /// The numbers go up but are not without gaps: a row that was not kept in the end still
    /// used one up. They follow the order in which rows were added, not the order in which
    /// the changes that added them were committed.
    /// </para>
    /// </remarks>
    public bool IsGenerated { get; init; }
}
