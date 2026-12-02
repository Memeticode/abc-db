#nullable enable

namespace AbcDb;

/// <summary>Reads a procedure's parameters and definition from database metadata. The answer is null when the procedure does not exist.</summary>
public sealed record GetProcedureQuery(SqlObjectName Name) : ISqlQuery<SqlProcedure?>;
