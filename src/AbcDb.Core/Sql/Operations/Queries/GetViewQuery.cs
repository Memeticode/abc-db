#nullable enable

namespace AbcDb;

/// <summary>Reads a view's definition and output columns from database metadata. The answer is null when the view does not exist.</summary>
public sealed record GetViewQuery(SqlObjectName Name) : ISqlQuery<SqlView?>;
