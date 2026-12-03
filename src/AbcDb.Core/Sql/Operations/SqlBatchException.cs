namespace AbcDb;

/// <summary>
/// A <see cref="BatchCommand"/> stopped because one of its commands failed. Nothing the batch
/// did was kept: the database is as it was before the batch started.
/// </summary>
public sealed class SqlBatchException : Exception
{
    public SqlBatchException(SqlBatchFailure failure, int commandCount, Exception innerException)
        : base(
            $"Command {failure.CommandIndex + 1} of {commandCount} failed " +
            $"({SqlCommandDescriptions.Describe(failure.Command)}): {failure.Reason} " +
            "No changes were applied.",
            innerException)
    {
        Failure = failure;
    }

    /// <summary>The command that failed and why.</summary>
    public SqlBatchFailure Failure { get; }
}
