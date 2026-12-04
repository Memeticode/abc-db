using System.Threading;
using System.Threading.Tasks;

namespace AbcDw;

/// <summary>
/// Runs commands and queries against one SQL database.
/// Each database engine provides its own implementation, which turns an operation into that engine's SQL.
/// </summary>
/// <remarks>
/// The controller knows about SQL objects only. It has no knowledge of transformations,
/// the ontology, or mappings.
/// </remarks>
public interface ISqlDbController
{
    /// <summary>The pieces of SQL text that are particular to this controller's database engine.</summary>
    ISqlDialect Dialect { get; }

    /// <summary>Applies a change to the database.</summary>
    /// <exception cref="System.NotSupportedException">The engine does not support this command.</exception>
    Task ExecuteAsync(ISqlCommand command, CancellationToken cancellationToken = default);

    /// <summary>Reads from the database without changing it.</summary>
    /// <exception cref="System.NotSupportedException">The engine does not support this query.</exception>
    Task<TResult> QueryAsync<TResult>(ISqlQuery<TResult> query, CancellationToken cancellationToken = default);

    /// <summary>
    /// Starts a unit of work that commands and queries are run through one at a time. Nothing
    /// is kept until the batch is committed. The caller disposes it.
    /// </summary>
    Task<ISqlBatch> BeginBatchAsync(CancellationToken cancellationToken = default);
}
