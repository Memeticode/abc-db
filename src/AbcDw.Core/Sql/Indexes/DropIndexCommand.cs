namespace AbcDw;

/// <summary>
/// Drops an index from a table. Does nothing when the table does not exist or has no index of
/// that name.
/// </summary>
/// <param name="Table">The table the index is on.</param>
/// <param name="Index">The name of the index.</param>
/// <remarks>
/// The database refuses to drop a unique index that a foreign key refers to. Drop the foreign
/// key first.
/// </remarks>
public sealed record DropIndexCommand(SqlObjectName Table, string Index) : ISqlCommand;
