namespace AbcDw;

/// <summary>
/// Lists the tables of a schema in name order. Views are not listed. The list is empty when
/// the schema does not exist.
/// </summary>
public sealed record GetTablesQuery(string Schema) : ISqlQuery<IReadOnlyList<SqlObjectName>>;
