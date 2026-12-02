#nullable enable

using System.Collections.Generic;

namespace AbcDb;

public sealed class OntologyRuleDefinition : OntologyObjectDefinition
{
    public override OntologyObjectKind Kind => OntologyObjectKind.Rule;
    public OntologyRuleKind? RuleKind { get; init; }
    public OntologySubjectKind? SubjectKind { get; init; }
    public string? SubjectId { get; init; }
    public string? Statement { get; init; }
    public IReadOnlyList<string> ReferencedPopulations { get; init; } = [];
    public IReadOnlyList<string> ReferencedRelations { get; init; } = [];
    public IReadOnlyList<string> ReferencedRules { get; init; } = [];
}
