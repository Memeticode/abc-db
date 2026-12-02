#nullable enable

using System.Collections.Generic;

namespace AbcDb;

public sealed class RelationMappingDefinition
{
    public required string RelationId { get; init; }
    public required string TransformationId { get; init; }

    /// <summary>Output columns in the source population mapping's identity order.</summary>
    public required IReadOnlyList<string> SourceIdentityColumns { get; init; }

    /// <summary>Output columns in the target population mapping's identity order.</summary>
    public required IReadOnlyList<string> TargetIdentityColumns { get; init; }
}
