#nullable enable

using System.Collections.Generic;

namespace AbcDb;

public sealed class OntologyPopulationDefinition : OntologyObjectDefinition
{
    public override OntologyObjectKind Kind => OntologyObjectKind.Population;

    /// <summary>Direct parents in authored order. The order has no semantic effect.</summary>
    public IReadOnlyList<string> SubsetOf { get; init; } = [];

    public OntologyMembershipKind? MembershipKind { get; init; }

    /// <summary>Local membership rules, combined with logical AND.</summary>
    public IReadOnlyList<string> RuleIds { get; init; } = [];
}
