#nullable enable

using System.Collections.Generic;

namespace AbcDw;

public sealed class SqlTable : SqlObject
{
    public override SqlObjectKind Kind => SqlObjectKind.Table;

    /// <summary>Columns in table order.</summary>
    public required IReadOnlyList<SqlColumn> Columns { get; init; }

    /// <summary>The columns that uniquely identify a row, in key order. Empty when the table has no key.</summary>
    public IReadOnlyList<SqlColumnName> KeyColumns { get; init; } = [];
}
