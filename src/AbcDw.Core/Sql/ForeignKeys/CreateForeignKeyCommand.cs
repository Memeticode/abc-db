namespace AbcDw;

/// <summary>Adds a foreign key to an existing table.</summary>
/// <param name="Table">The table whose rows will refer to another table.</param>
/// <param name="ForeignKey">The foreign key to create.</param>
/// <remarks>
/// <para>
/// The foreign key must follow <see cref="SqlForeignKeyRules"/>, taking the table's existing
/// foreign keys into account. The command fails with <see cref="InvalidOperationException"/>
/// when the table or the referenced table does not exist, or the foreign key's name is already
/// taken in the schema by a constraint of any table or by a table, view, procedure, or function. The database refuses the foreign key when a row already in the table
/// refers to a missing row.
/// </para>
/// <para>
/// On SQL Server, a text or binary column of the foreign key is given the size of a key column
/// if it does not have one yet: 450 characters or 900 bytes. That fails, and nothing is
/// changed, when the column already holds a longer value.
/// </para>
/// </remarks>
public sealed record CreateForeignKeyCommand(SqlObjectName Table, SqlForeignKey ForeignKey) : ISqlCommand;
