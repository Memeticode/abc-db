namespace AbcDb;

/// <summary>Drops the object. Does nothing when the object does not exist.</summary>
public sealed record DropObjectCommand(SqlObjectName Name, SqlObjectKind Kind) : ISqlCommand;
