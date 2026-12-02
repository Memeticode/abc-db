#nullable enable

namespace AbcDb;

/// <summary>A table, view, procedure, or function in a SQL database.</summary>
public abstract class SqlObject
{
    public abstract SqlObjectKind Kind { get; }

    /// <summary>The schema and local name of the object.</summary>
    public required SqlObjectName Name { get; init; }
}
