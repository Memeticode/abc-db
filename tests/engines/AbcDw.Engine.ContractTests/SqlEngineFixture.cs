using Xunit;

namespace AbcDw.Engine.ContractTests;

/// <summary>
/// What an engine's test project supplies so the contract tests can run against that engine:
/// a running database with the <c>transform</c> and <c>warehouse</c> schemas, the controller
/// under test, and the few setup steps that cannot be written in engine-neutral SQL.
/// </summary>
public abstract class SqlEngineFixture : IAsyncLifetime
{
    /// <summary>The controller under test.</summary>
    public abstract ISqlDbController Controller { get; }

    public abstract ValueTask InitializeAsync();

    public abstract ValueTask DisposeAsync();

    /// <summary>
    /// Inserts rows into an existing table directly, without going through the controller.
    /// Each value is null or the .NET type listed on <see cref="SqlRowSet"/> for its column.
    /// </summary>
    public abstract Task InsertRowsAsync(
        SqlObjectName table, IReadOnlyList<string> columns, params object?[][] rows);

    /// <summary>
    /// Sets a text column to one value in every row of a table directly, in one statement,
    /// without going through the controller.
    /// </summary>
    public abstract Task SetColumnAsync(SqlObjectName table, string column, string value);

    /// <summary>Deletes every row of a table directly, without going through the controller.</summary>
    public abstract Task DeleteRowsAsync(SqlObjectName table);

    /// <summary>
    /// Creates a table with an <c>id</c> column (<see cref="SqlDataKind.Int64"/>) and an
    /// <c>outline</c> column of a type that no <see cref="SqlDataKind"/> represents,
    /// holding one row whose <c>id</c> is 7.
    /// </summary>
    public abstract Task CreateTableWithUnsupportedColumnAsync(SqlObjectName table);

    /// <summary>How a routine body refers to one of its parameters, for example <c>@name</c>.</summary>
    public abstract string ParameterReference(string parameterName);

    /// <summary>Returns a lowercase name that no other test uses, so tests can share one database.</summary>
    public static string Unique(string prefix) => $"{prefix}_{Guid.NewGuid():N}";
}
