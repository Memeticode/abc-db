namespace AbcDw;

/// <summary>
/// Reads a trigger's table, events, and definition from database metadata. The answer is null
/// when the trigger does not exist.
/// </summary>
/// <remarks>
/// The query fails with <see cref="NotSupportedException"/> for a trigger that
/// <see cref="SqlTrigger"/> cannot describe, such as one that runs once per row or in place of the change.
/// </remarks>
public sealed record GetTriggerQuery(SqlObjectName Name) : ISqlQuery<SqlTrigger?>;
