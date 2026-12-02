#nullable enable

using System.Collections.Generic;
using System.Text.Json.Nodes;

namespace AbcDb;

public abstract class OntologyObjectDefinition
{
    public abstract OntologyObjectKind Kind { get; }

    public required string Id { get; init; }
    public string? Name { get; init; }
    public string Label => Name ?? Id;

    /// <summary>Markdown with line endings normalized to LF, or null when missing.</summary>
    public string? Markdown { get; init; }

    /// <summary>The parsed definition in authored key and list order. Treat as read-only.</summary>
    public JsonObject? Source { get; init; }

    /// <summary>Source spans keyed by JSON Pointer.</summary>
    public IReadOnlyDictionary<string, SourceSpan> Spans { get; init; } =
        new Dictionary<string, SourceSpan>();
}
