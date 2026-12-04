namespace AbcDw;

/// <summary>
/// Drops a foreign key from a table. Does nothing when the table does not exist or has no
/// foreign key of that name.
/// </summary>
/// <param name="Table">The table the foreign key is on.</param>
/// <param name="ForeignKey">The name of the foreign key.</param>
public sealed record DropForeignKeyCommand(SqlObjectName Table, string ForeignKey) : ISqlCommand;
