using static AbcDw.Engine.Postgres.PostgresSql;

namespace AbcDw.Engine.Postgres;

// Triggers. PostgreSQL has no trigger that holds its own statements: a trigger calls a trigger
// function. And a trigger that reads the changed rows as tables can run after one kind of
// change only. So one SqlTrigger becomes a trigger function of the same name, plus one
// PostgreSQL trigger for each kind of change, named after the function with a suffix.
public sealed partial class PostgresSqlDbController
{
    private const string TriggerBodySuffix = "\nRETURN NULL;\nEND\n";

    // Bits of pg_trigger.tgtype.
    private const int TriggerPerRow = 1;
    private const int TriggerBefore = 2;
    private const int TriggerOnInsert = 4;
    private const int TriggerOnDelete = 8;
    private const int TriggerOnUpdate = 16;
    private const int TriggerOnTruncate = 32;
    private const int TriggerInsteadOf = 64;

    /// <summary>How one kind of change maps to a PostgreSQL trigger.</summary>
    /// <param name="Event">The kind of change.</param>
    /// <param name="Suffix">What is added to the trigger function's name to name the trigger.</param>
    /// <param name="Keyword">The SQL keyword for the kind of change.</param>
    /// <param name="Referencing">The tables of changed rows that exist for this kind of change.</param>
    private sealed record TriggerPart(SqlTriggerEvents Event, string Suffix, string Keyword, string Referencing);

    private static readonly TriggerPart[] TriggerParts =
    [
        new(SqlTriggerEvents.Insert, "__insert", "INSERT", "NEW TABLE AS inserted"),
        new(SqlTriggerEvents.Update, "__update", "UPDATE", "OLD TABLE AS deleted NEW TABLE AS inserted"),
        new(SqlTriggerEvents.Delete, "__delete", "DELETE", "OLD TABLE AS deleted"),
    ];

    private async Task CreateOrReplaceTriggerAsync(SqlTrigger trigger, CancellationToken cancellationToken)
    {
        SqlTriggerRules.Check(trigger);

        var label = $"{trigger.Name.Schema}.{trigger.Name.Name}";
        var function = Quote(trigger.Name);
        var table = Quote(trigger.Table);
        // Quoting checks each name's length, so a trigger name too long for its suffix is refused here.
        var triggerNames = TriggerParts.ToDictionary(part => part, part => Quote(trigger.Name.Name + part.Suffix));

        if (!await ObjectExistsAsync(trigger.Table, SqlObjectKind.Table, cancellationToken))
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

        // CREATE OR REPLACE would silently overwrite an ordinary function of the same name.
        if (await RoutineExistsAsync(trigger.Name, isTriggerFunction: false, cancellationToken))
        {
            throw new InvalidOperationException(
                $"Cannot create trigger {label} because a function or procedure already has that name.");
        }

        var statements = trigger.Definition.Trim();
        if (!statements.EndsWith(';'))
        {
            statements += ";";
        }

        var wrapped = $"{ProcedureBodyPrefix}{statements}{TriggerBodySuffix}";
        var tag = DollarTag(wrapped);
        var sql = new List<string>
        {
            $"CREATE OR REPLACE FUNCTION {function}() RETURNS trigger LANGUAGE plpgsql AS {tag}{wrapped}{tag}",
        };

        // The kinds of change can differ from the last time, so every trigger is made again.
        sql.AddRange(TriggerParts.Select(part => $"DROP TRIGGER IF EXISTS {triggerNames[part]} ON {table}"));
        sql.AddRange(TriggerParts
            .Where(part => trigger.Events.HasFlag(part.Event))
            .Select(part =>
                $"CREATE TRIGGER {triggerNames[part]} AFTER {part.Keyword} ON {table} " +
                $"REFERENCING {part.Referencing} FOR EACH STATEMENT EXECUTE FUNCTION {function}()"));

        await RunInTransactionAsync(sql, cancellationToken);
    }

    private async Task DropObjectAsync(DropObjectCommand command, CancellationToken cancellationToken)
    {
        var name = Quote(command.Name);
        switch (command.Kind)
        {
            case SqlObjectKind.Trigger:
                // Dropping the trigger function takes its triggers with it.
                if (await RoutineExistsAsync(command.Name, isTriggerFunction: true, cancellationToken))
                {
                    await RunAsync($"DROP FUNCTION {name}() CASCADE", cancellationToken);
                }

                break;

            case SqlObjectKind.Table:
                // PostgreSQL drops a table's triggers with it but leaves their functions behind.
                var functions = await GetTriggerFunctionsAsync(command.Name, cancellationToken);
                var statements = functions
                    .Select(function => $"DROP FUNCTION IF EXISTS {Quote(function)}()")
                    .Prepend($"DROP TABLE IF EXISTS {name}")
                    .ToList();
                await RunInTransactionAsync(statements, cancellationToken);
                break;

            default:
                await RunAsync($"DROP {KindKeyword(command.Kind)} IF EXISTS {name}", cancellationToken);
                break;
        }
    }

    /// <summary>The trigger functions behind the triggers that this engine created on a table.</summary>
    private Task<List<SqlObjectName>> GetTriggerFunctionsAsync(SqlObjectName table, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT DISTINCT pn.nspname::text, p.proname::text
            FROM pg_trigger t
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_proc p ON p.oid = t.tgfoid
            JOIN pg_namespace pn ON pn.oid = p.pronamespace
            WHERE n.nspname = @schema AND c.relname = @name AND NOT t.tgisinternal
              AND t.tgname::text = ANY (ARRAY[p.proname || '__insert', p.proname || '__update', p.proname || '__delete'])
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", table.Schema),
            ("name", table.Name));
    }

    /// <summary>Whether a routine of that name exists that is, or is not, a trigger function.</summary>
    private async Task<bool> RoutineExistsAsync(
        SqlObjectName name, bool isTriggerFunction, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            """
            SELECT 1
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            WHERE n.nspname = @schema AND p.proname = @name
              AND (p.prorettype = 'trigger'::regtype) = @trigger
            """,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("trigger", isTriggerFunction));
        return rows.Count > 0;
    }

    private async Task<bool> TriggerExistsAsync(SqlObjectName name, CancellationToken cancellationToken) =>
        (await GetTriggerRowsAsync(name, cancellationToken)).Count > 0;

    /// <summary>One PostgreSQL trigger that calls a trigger function.</summary>
    private sealed record CatalogTrigger(string Source, SqlObjectName Table, int Type);

    /// <summary>The PostgreSQL triggers that call the trigger function of that name. A function nothing calls gives none.</summary>
    private Task<List<CatalogTrigger>> GetTriggerRowsAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT p.prosrc, tn.nspname::text, c.relname::text, t.tgtype::int
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            JOIN pg_trigger t ON t.tgfoid = p.oid AND NOT t.tgisinternal
            JOIN pg_class c ON c.oid = t.tgrelid
            JOIN pg_namespace tn ON tn.oid = c.relnamespace
            WHERE n.nspname = @schema AND p.proname = @name AND p.prorettype = 'trigger'::regtype
            """,
            reader => new CatalogTrigger(
                reader.GetString(0), new SqlObjectName(reader.GetString(1), reader.GetString(2)), reader.GetInt32(3)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    private async Task<SqlTrigger?> GetTriggerAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var rows = await GetTriggerRowsAsync(name, cancellationToken);
        if (rows.Count == 0)
        {
            return null;
        }

        var label = $"Trigger {name.Schema}.{name.Name}";
        if (rows.Select(row => row.Table).Distinct().Count() > 1)
        {
            throw new NotSupportedException($"{label} runs on more than one table, which ABCDw does not support.");
        }

        var events = SqlTriggerEvents.None;
        foreach (var row in rows)
        {
            if ((row.Type & (TriggerPerRow | TriggerBefore | TriggerInsteadOf | TriggerOnTruncate)) != 0)
            {
                throw new NotSupportedException(
                    $"{label} runs once per row, before or in place of the change, or on truncate, " +
                    "which ABCDw does not support.");
            }

            events |= (row.Type & TriggerOnInsert) != 0 ? SqlTriggerEvents.Insert : SqlTriggerEvents.None;
            events |= (row.Type & TriggerOnUpdate) != 0 ? SqlTriggerEvents.Update : SqlTriggerEvents.None;
            events |= (row.Type & TriggerOnDelete) != 0 ? SqlTriggerEvents.Delete : SqlTriggerEvents.None;
        }

        // Strip the wrapper that CreateOrReplaceTriggerAsync adds, so the definition reads back
        // as the statements that were passed in.
        var body = rows[0].Source;
        if (body.StartsWith(ProcedureBodyPrefix, StringComparison.Ordinal)
            && body.EndsWith(TriggerBodySuffix, StringComparison.Ordinal)
            && body.Length >= ProcedureBodyPrefix.Length + TriggerBodySuffix.Length)
        {
            body = body[ProcedureBodyPrefix.Length..^TriggerBodySuffix.Length];
        }

        return new SqlTrigger { Name = name, Table = rows[0].Table, Events = events, Definition = body };
    }
}
