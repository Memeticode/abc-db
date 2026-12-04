#nullable enable

using System.Collections.Generic;

namespace AbcDw;

public sealed class PopulationMappingDefinition
{
    public required string PopulationId { get; init; }
    public required string TransformationId { get; init; }

    /// <summary>Ordered output columns that identify a population member.</summary>
    public required IReadOnlyList<string> IdentityColumns { get; init; }
}
