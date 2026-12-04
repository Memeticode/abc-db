namespace AbcDw;

/// <summary>Asks whether an object of the given kind exists under the given name.</summary>
public sealed record ObjectExistsQuery(SqlObjectName Name, SqlObjectKind Kind) : ISqlQuery<bool>;
