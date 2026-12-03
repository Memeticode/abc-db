namespace AbcDb;

/// <summary>What a batch of commands would do if it were run now.</summary>
public sealed class SqlBatchPreview
{
    /// <summary>
    /// One step per command the trial run reached, in order. When a command fails, its step is
    /// the last one: the commands after it were not tried.
    /// </summary>
    public required IReadOnlyList<SqlBatchStep> Steps { get; init; }

    /// <summary>The command that would fail and why, or null when the whole batch would succeed.</summary>
    public SqlBatchFailure? Failure { get; init; }

    /// <summary>True when every command in the batch would succeed.</summary>
    public bool WouldSucceed => Failure is null;
}

/// <summary>What one command in a batch would do.</summary>
/// <param name="Command">The command.</param>
/// <param name="Description">A short description of the command in plain words.</param>
/// <param name="Statements">
/// The SQL statements the engine runs for this command against the database as it is now, in
/// order. A command can need several, for example dropping and re-creating a view whose columns
/// changed. For a command that failed, these are the statements run up to and including the failing one.
/// </param>
public sealed record SqlBatchStep(ISqlCommand Command, string Description, IReadOnlyList<string> Statements);

/// <summary>The command that stopped a batch.</summary>
/// <param name="CommandIndex">The position of the failed command in the batch, starting at 0.</param>
/// <param name="Command">The command that failed.</param>
/// <param name="Reason">Why it failed, as reported by the engine or the database.</param>
public sealed record SqlBatchFailure(int CommandIndex, ISqlCommand Command, string Reason);
