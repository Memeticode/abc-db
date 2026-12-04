using static AbcDw.Engine.SqlServer.SqlServerSql;

namespace AbcDw.Engine.SqlServer;

// Triggers. A SQL Server AFTER trigger already runs once per statement and reads the changed
// rows from the inserted and deleted tables, so one SqlTrigger is one SQL Server trigger.
public sealed partial class SqlServerSqlDbController
{
    private static readonly string[] TriggerTypes = ["TR"];

    private async Task CreateOrReplaceTriggerAsync(SqlTrigger trigger, CancellationToken cancellationToken)
    {
        SqlTriggerRules.Check(trigger);

        var label = $"{trigger.Name.Schema}.{trigger.Name.Name}";
        var name = Quote(trigger.Name);
        var table = Quote(trigger.Table);

        if (!await ObjectExistsAsync(trigger.Table, TableTypes, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} because table {trigger.Table.Schema}.{trigger.Table.Name} does not exist.");
        }

        var existing = await GetTriggerAsync(trigger.Name, cancellationToken);
        if (existing is not null && existing.Table != trigger.Table)
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} on table {trigger.Table.Schema}.{trigger.Table.Name} because a " +
                $"trigger of that name already exists on table {existing.Table.Schema}.{existing.Table.Name}.");
        }

        if (await ObjectExistsAsync(trigger.Name, [.. ProcedureTypes, .. FunctionTypes], cancellationToken))
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} because a function or procedure already has that name.");
        }

        var events = string.Join(
            ", ", SqlTriggerRules.Split(trigger.Events).Select(single => single.ToString().ToUpperInvariant()));
        await RunAsync(
            $"CREATE OR ALTER TRIGGER {name} ON {table} AFTER {events}" +
            $"{BodyStart}{ProcedureOpen}{trigger.Definition.Trim()}{ProcedureClose}",
            cancellationToken);
    }

    private async Task<SqlTrigger?> GetTriggerAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var definition = await GetDefinitionAsync(name, TriggerTypes, cancellationToken);
        if (definition is null)
        {
            return null;
        }

        var label = $"Trigger {name.Schema}.{name.Name}";
        var rows = await ReadAsync(
            """
            SELECT ps.name, po.name, t.is_instead_of_trigger, te.type_desc
            FROM sys.triggers t
            JOIN sys.objects o ON o.object_id = t.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.objects po ON po.object_id = t.parent_id
            JOIN sys.schemas ps ON ps.schema_id = po.schema_id
            JOIN sys.trigger_events te ON te.object_id = t.object_id
            WHERE s.name = @schema AND o.name = @name AND t.parent_class = 1
            """,
            reader => (
                Table: new SqlObjectName(reader.GetString(0), reader.GetString(1)),
                InsteadOf: reader.GetBoolean(2),
                Event: reader.GetString(3)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        if (rows.Count == 0 || rows[0].InsteadOf)
        {
            throw new NotSupportedException(
                $"{label} runs in place of the change or is not on a table, which ABCDw does not support.");
        }

        var events = SqlTriggerEvents.None;
        foreach (var row in rows)
        {
            events |= row.Event switch
            {
                "INSERT" => SqlTriggerEvents.Insert,
                "UPDATE" => SqlTriggerEvents.Update,
                "DELETE" => SqlTriggerEvents.Delete,
                _ => throw new NotSupportedException(
                    $"{label} runs on {row.Event}, which ABCDw does not support."),
            };
        }

        return new SqlTrigger
        {
            Name = name,
            Table = rows[0].Table,
            Events = events,
            Definition = Body(definition, ProcedureOpen, ProcedureClose),
        };
    }
}
