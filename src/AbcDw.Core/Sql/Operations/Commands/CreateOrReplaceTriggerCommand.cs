namespace AbcDw;

/// <summary>Creates the trigger, or replaces its events and definition when it already exists.</summary>
/// <remarks>
/// The trigger must follow <see cref="SqlTriggerRules"/>. The command fails with
/// <see cref="InvalidOperationException"/> when the table does not exist, when a trigger of
/// that name already exists on another table, or when the name is already used by a routine.
/// </remarks>
public sealed record CreateOrReplaceTriggerCommand(SqlTrigger Trigger) : ISqlCommand;
