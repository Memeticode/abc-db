#nullable enable

namespace AbcDb;

public sealed class RuleMappingDefinition
{
    public required string RuleId { get; init; }

    /// <summary>A SQL view that returns one row per violation.</summary>
    public required SqlObjectName ViolationView { get; init; }
}
