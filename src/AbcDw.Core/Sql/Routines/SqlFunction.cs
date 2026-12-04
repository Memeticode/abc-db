#nullable enable

using System.Collections.Generic;

namespace AbcDw;

/// <summary>A function that returns either a single value or a set of rows.</summary>
public sealed class SqlFunction : SqlObject
{
    public override SqlObjectKind Kind => SqlObjectKind.Function;

    /// <summary>Parameters in declaration order.</summary>
    public IReadOnlyList<SqlRoutineParameter> Parameters { get; init; } = [];

    /// <summary>The type of the single value returned, or null when the function returns rows.</summary>
    public SqlDataKind? ReturnKind { get; init; }

    /// <summary>The columns of the rows returned, in order. Empty when the function returns a single value.</summary>
    public IReadOnlyList<SqlColumn> ReturnColumns { get; init; } = [];

    /// <summary>The function body in the database engine's own SQL dialect.</summary>
    public required string Definition { get; init; }
}
