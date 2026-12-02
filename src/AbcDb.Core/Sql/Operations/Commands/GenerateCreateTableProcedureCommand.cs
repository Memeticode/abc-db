namespace AbcDb;

/// <summary>
/// Creates or replaces a procedure that creates the given table.
/// The database engine writes the procedure body in its own SQL dialect.
/// </summary>
/// <param name="Procedure">The name of the procedure to create.</param>
/// <param name="Table">The table the procedure creates when it runs.</param>
public sealed record GenerateCreateTableProcedureCommand(
    SqlObjectName Procedure,
    SqlTable Table) : ISqlCommand;
