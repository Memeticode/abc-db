namespace AbcDb;

/// <summary>Creates the procedure, or replaces its definition when it already exists.</summary>
public sealed record CreateOrReplaceProcedureCommand(SqlProcedure Procedure) : ISqlCommand;
