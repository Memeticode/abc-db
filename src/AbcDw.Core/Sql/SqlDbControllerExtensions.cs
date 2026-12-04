namespace AbcDw;

/// <summary>Shorter ways to call an <see cref="ISqlDbController"/> when there is no context to pass.</summary>
public static class SqlDbControllerExtensions
{
    /// <summary>Applies a change to the database, with no context.</summary>
    public static Task ExecuteAsync(
        this ISqlDbController controller, ISqlCommand command, CancellationToken cancellationToken) =>
        controller.ExecuteAsync(command, null, cancellationToken);

    /// <summary>Reads from the database without changing it, with no context.</summary>
    public static Task<TResult> QueryAsync<TResult>(
        this ISqlDbController controller, ISqlQuery<TResult> query, CancellationToken cancellationToken) =>
        controller.QueryAsync(query, null, cancellationToken);

    /// <summary>Starts a unit of work with no context.</summary>
    public static Task<ISqlBatch> BeginBatchAsync(this ISqlDbController controller, CancellationToken cancellationToken) =>
        controller.BeginBatchAsync(null, cancellationToken);
}
