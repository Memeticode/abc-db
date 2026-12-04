namespace AbcDw;

/// <summary>Adds an index to an existing table.</summary>
/// <param name="Table">The table to index.</param>
/// <param name="Index">The index to create.</param>
/// <remarks>
/// <para>
/// The index must follow <see cref="SqlIndexRules"/>. The command fails with
/// <see cref="InvalidOperationException"/> when the table does not exist, or when an
/// index of any table in the schema, or a table or view in the schema, already has the index's
/// name. A unique index fails when the rows already in the table repeat a key.
/// </para>
/// <para>
/// On SQL Server, a text or binary column that the index is ordered by is given an indexable
/// size if it does not have one yet: 450 characters or 900 bytes. That fails, and nothing is
/// changed, when the column already holds a longer value.
/// </para>
/// </remarks>
public sealed record CreateIndexCommand(SqlObjectName Table, SqlIndex Index) : ISqlCommand;
