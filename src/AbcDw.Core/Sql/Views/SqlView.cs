#nullable enable

using System.Collections.Generic;

namespace AbcDw;

public sealed class SqlView : SqlObject
{
    public override SqlObjectKind Kind => SqlObjectKind.View;

    /// <summary>The view's SELECT statement in the database engine's own SQL dialect.</summary>
    public required string Definition { get; init; }

    /// <summary>
    /// Output columns in select order, as reported by the database.
    /// Empty when the view has not been created yet.
    /// </summary>
    public IReadOnlyList<SqlColumn> Columns { get; init; } = [];
}
