namespace AbcDw;

/// <summary>
/// Reports the columns a SELECT statement would return, without running it for its rows.
/// </summary>
/// <param name="Sql">A single SELECT statement in the database engine's own SQL dialect.</param>
/// <remarks>
/// Use this to learn the columns a view will have before the view is created or replaced, for
/// example to work out with <see cref="SqlColumnDiff"/> how its output table has to change.
/// The query fails with <see cref="InvalidOperationException"/> when the statement is not valid,
/// and with <see cref="NotSupportedException"/> when a column's type has no data kind.
/// Columns are reported as allowing null when the engine cannot tell.
/// </remarks>
public sealed record GetQueryColumnsQuery(string Sql) : ISqlQuery<IReadOnlyList<SqlColumn>>;
