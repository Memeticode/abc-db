using System.Collections.Generic;

namespace AbcDb;

/// <summary>Lists the tables, views, and functions that a view reads from directly, according to database metadata.</summary>
public sealed record GetViewDependenciesQuery(SqlObjectName View) : ISqlQuery<IReadOnlyList<SqlObjectName>>;
