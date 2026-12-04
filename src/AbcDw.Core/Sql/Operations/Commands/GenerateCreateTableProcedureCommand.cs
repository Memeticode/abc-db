namespace AbcDw;

/// <summary>
/// Creates or replaces a procedure that creates the given table.
/// The database engine writes the procedure body in its own SQL dialect.
/// </summary>
/// <param name="Procedure">The name of the procedure to create.</param>
/// <param name="Table">The table the procedure creates when it runs.</param>
/// <remarks>
/// A table a foreign key refers to does not have to exist yet. It must exist by the time the
/// procedure runs.
/// </remarks>
public sealed record GenerateCreateTableProcedureCommand(
    SqlObjectName Procedure,
    SqlTable Table) : ISqlCommand;
