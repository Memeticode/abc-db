namespace AbcDw;

/// <summary>
/// Reads one foreign key of a table from database metadata. The answer is null when the table
/// does not exist, has no foreign key of that name, or the foreign key is one
/// <see cref="SqlForeignKey"/> cannot describe.
/// </summary>
/// <remarks><see cref="GetTableQuery"/> reads all of a table's foreign keys at once.</remarks>
public sealed record GetForeignKeyQuery(SqlObjectName Table, string ForeignKey) : ISqlQuery<SqlForeignKey?>;
