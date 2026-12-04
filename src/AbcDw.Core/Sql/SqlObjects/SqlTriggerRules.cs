namespace AbcDw;

/// <summary>
/// The rules every database engine applies to a trigger, so a trigger is accepted or rejected
/// the same way whichever engine creates it.
/// </summary>
public static class SqlTriggerRules
{
    /// <summary>Checks that the trigger can be created on any engine.</summary>
    /// <exception cref="ArgumentException">
    /// The trigger has no events or an unknown one, has no statements, is in a different
    /// schema from its table, or has the same name as its table.
    /// </exception>
    public static void Check(SqlTrigger trigger)
    {
        var label = $"Trigger {trigger.Name.Schema}.{trigger.Name.Name}";

        if (trigger.Events is SqlTriggerEvents.None)
        {
            throw new ArgumentException($"{label} needs at least one kind of change to run after.");
        }

        if ((trigger.Events & ~SqlTriggerEvents.All) != 0)
        {
            throw new ArgumentException($"{label} has an unknown kind of change '{trigger.Events}'.");
        }

        if (string.IsNullOrWhiteSpace(trigger.Definition))
        {
            throw new ArgumentException($"{label} has no statements to run.");
        }

        if (trigger.Name.Schema != trigger.Table.Schema)
        {
            throw new ArgumentException(
                $"{label} must be in the same schema as its table, {trigger.Table.Schema}.{trigger.Table.Name}.");
        }

        if (trigger.Name == trigger.Table)
        {
            throw new ArgumentException($"{label} cannot have the same name as its table.");
        }
    }

    /// <summary>The single kinds of change in a combination, in the order insert, update, delete.</summary>
    public static IReadOnlyList<SqlTriggerEvents> Split(SqlTriggerEvents events) =>
        new[] { SqlTriggerEvents.Insert, SqlTriggerEvents.Update, SqlTriggerEvents.Delete }
            .Where(single => events.HasFlag(single))
            .ToArray();
}
