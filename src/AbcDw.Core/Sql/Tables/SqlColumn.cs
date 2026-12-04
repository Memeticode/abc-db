#nullable enable

namespace AbcDw;

/// <summary>A column of a table, a view, or a function's result set.</summary>
public sealed class SqlColumn
{
    public required SqlColumnName Name { get; init; }
    public required SqlDataKind DataKind { get; init; }
    public bool IsNullable { get; init; } = true;
}
