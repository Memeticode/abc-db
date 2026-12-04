namespace AbcDw;

/// <summary>Creates the view, or replaces its definition when it already exists.</summary>
public sealed record CreateOrReplaceViewCommand(SqlView View) : ISqlCommand;
