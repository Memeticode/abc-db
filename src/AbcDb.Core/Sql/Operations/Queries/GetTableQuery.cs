#nullable enable

namespace AbcDb;

/// <summary>Reads a table's columns and key from database metadata. The answer is null when the table does not exist.</summary>
public sealed record GetTableQuery(SqlObjectName Name) : ISqlQuery<SqlTable?>;
