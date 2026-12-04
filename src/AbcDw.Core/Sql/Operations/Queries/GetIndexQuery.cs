namespace AbcDw;

/// <summary>
/// Reads one index of a table from database metadata. The answer is null when the table does
/// not exist, has no index of that name, or the index is one <see cref="SqlIndex"/> cannot describe.
/// </summary>
/// <remarks><see cref="GetTableQuery"/> reads all of a table's indexes at once.</remarks>
public sealed record GetIndexQuery(SqlObjectName Table, string Index) : ISqlQuery<SqlIndex?>;
