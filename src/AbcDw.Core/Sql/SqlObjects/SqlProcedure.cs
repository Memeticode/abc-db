#nullable enable

using System.Collections.Generic;

namespace AbcDw;

public sealed class SqlProcedure : SqlObject
{
    public override SqlObjectKind Kind => SqlObjectKind.Procedure;

    /// <summary>Parameters in declaration order.</summary>
    public IReadOnlyList<SqlRoutineParameter> Parameters { get; init; } = [];

    /// <summary>The procedure body in the database engine's own SQL dialect.</summary>
    public required string Definition { get; init; }
}
