namespace AbcDw;

/// <summary>Runs a procedure that takes no parameters.</summary>
public sealed record ExecuteProcedureCommand(SqlObjectName Procedure) : ISqlCommand;
