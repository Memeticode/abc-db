namespace AbcDw;

// Dropping objects and checking that they exist.
public abstract partial class SqlDbController
{
    /// <summary>
    /// Drops a table, view, procedure, function, or trigger. Does nothing when it does not
    /// exist. Dropping a table also removes everything the engine keeps for its triggers.
    /// </summary>
    protected abstract Task DropObjectAsync(SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken);

    /// <summary>Whether an object of that name and kind exists.</summary>
    protected abstract Task<bool> ObjectExistsAsync(
        SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken);

    /// <summary>The SQL keyword for a kind of object, as used in DROP statements.</summary>
    protected string KindKeyword(SqlObjectKind kind) => kind switch
    {
        SqlObjectKind.Table => "TABLE",
        SqlObjectKind.View => "VIEW",
        SqlObjectKind.Procedure => "PROCEDURE",
        SqlObjectKind.Function => "FUNCTION",
        SqlObjectKind.Trigger => "TRIGGER",
        _ => throw new NotSupportedException($"The {EngineName} engine does not support object kind '{kind}'."),
    };
}
