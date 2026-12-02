#nullable enable

using System.Collections.Generic;

namespace AbcDb;

public sealed class OntologyRelationDefinition : OntologyObjectDefinition
{
    public override OntologyObjectKind Kind => OntologyObjectKind.Relation;
    public string? SourcePopulation { get; init; }
    public string? TargetPopulation { get; init; }
    public IReadOnlyList<string> ConstraintRuleIds { get; init; } = [];
}
