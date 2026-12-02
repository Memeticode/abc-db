#nullable enable

namespace AbcDb;

/// <summary>Reads a function's parameters, return shape, and definition from database metadata. The answer is null when the function does not exist.</summary>
public sealed record GetFunctionQuery(SqlObjectName Name) : ISqlQuery<SqlFunction?>;
