namespace AbcDw;

// Creating schemas and checking that they exist.
public abstract partial class SqlDbController
{
    /// <summary>The statement that creates a schema, and does nothing when it already exists.</summary>
    protected abstract string CreateSchemaSql(string schema);

    /// <summary>Whether a schema of that name exists.</summary>
    protected abstract Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken);
}
