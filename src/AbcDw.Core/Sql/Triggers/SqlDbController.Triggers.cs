namespace AbcDw;

// Creating and reading triggers.
public abstract partial class SqlDbController
{
    /// <summary>
    /// Creates the trigger, or replaces its events and definition. The trigger has passed
    /// <see cref="SqlTriggerRules"/>, its table exists, and no other table or routine has its name.
    /// </summary>
    /// <remarks>
    /// The trigger must run once per statement, after the change, and offer the changed rows
    /// to its statements as the tables <c>inserted</c> and <c>deleted</c>.
    /// </remarks>
    protected abstract Task CreateOrReplaceTriggerCoreAsync(SqlTrigger trigger, CancellationToken cancellationToken);

    /// <summary>Reads a trigger, or null when it does not exist.</summary>
    /// <exception cref="NotSupportedException">The trigger is one <see cref="SqlTrigger"/> cannot describe.</exception>
    protected abstract Task<SqlTrigger?> GetTriggerAsync(SqlObjectName name, CancellationToken cancellationToken);

    /// <summary>
    /// Whether a procedure or function already has the name, so that creating a trigger of
    /// that name would clash with it or replace it.
    /// </summary>
    protected abstract Task<bool> RoutineHasNameAsync(SqlObjectName name, CancellationToken cancellationToken);

    private async Task CreateOrReplaceTriggerAsync(SqlTrigger trigger, CancellationToken cancellationToken)
    {
        SqlTriggerRules.Check(trigger);

        var label = Label(trigger.Name);
        if (!await ObjectExistsAsync(trigger.Table, SqlObjectKind.Table, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} because table {Label(trigger.Table)} does not exist.");
        }

        var existing = await GetTriggerAsync(trigger.Name, cancellationToken);
        if (existing is not null && existing.Table != trigger.Table)
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} on table {Label(trigger.Table)} because a " +
                $"trigger of that name already exists on table {Label(existing.Table)}.");
        }

        if (await RoutineHasNameAsync(trigger.Name, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} because a function or procedure already has that name.");
        }

        await CreateOrReplaceTriggerCoreAsync(trigger, cancellationToken);
    }
}
