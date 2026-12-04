namespace AbcDw;

/// <summary>
/// SQL that the database runs by itself after rows of a table are added, changed, or removed.
/// </summary>
/// <remarks>
/// <para>
/// The model holds only the kind of trigger that works the same on every database engine. It
/// runs once for each statement that changes the table, after the change, and as part of it:
/// when the trigger fails, the change fails too. It runs even when the statement changed no
/// rows. Removing every row by truncating the table does not run it.
/// </para>
/// <para>
/// <see cref="SqlTriggerRules"/> lists what is allowed. Dropping the table drops its triggers.
/// </para>
/// </remarks>
public sealed class SqlTrigger : SqlObject
{
    public override SqlObjectKind Kind => SqlObjectKind.Trigger;

    /// <summary>The table whose changes run the trigger. It must be in the same schema as the trigger.</summary>
    public required SqlObjectName Table { get; init; }

    /// <summary>The kinds of change that run the trigger. At least one is needed.</summary>
    public required SqlTriggerEvents Events { get; init; }

    /// <summary>
    /// The statements the trigger runs, in the database engine's own SQL dialect.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The statements can read the rows the statement changed from two tables: <c>inserted</c>
    /// holds the new rows after an insert and the changed rows as they are now after an update,
    /// and <c>deleted</c> holds the removed rows after a delete and the changed rows as they
    /// were before an update.
    /// </para>
    /// <para>
    /// On SQL Server both tables always exist, and the one that does not apply is empty. On
    /// PostgreSQL the one that does not apply does not exist, so a trigger for several kinds
    /// of change must test <c>TG_OP</c> before it reads from either.
    /// </para>
    /// </remarks>
    public required string Definition { get; init; }
}
