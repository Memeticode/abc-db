namespace AbcDb;

/// <summary>Creates a table with the given columns and key. Fails when the table already exists.</summary>
public sealed record CreateTableCommand(SqlTable Table) : ISqlCommand;
