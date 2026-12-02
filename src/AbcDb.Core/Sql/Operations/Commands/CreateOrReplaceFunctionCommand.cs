namespace AbcDb;

/// <summary>Creates the function, or replaces its definition when it already exists.</summary>
public sealed record CreateOrReplaceFunctionCommand(SqlFunction Function) : ISqlCommand;
