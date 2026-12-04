namespace AbcDw;

/// <summary>Describes commands in plain words, for showing to a person before or after they run.</summary>
public static class SqlCommandDescriptions
{
    /// <summary>Returns a short description of what the command does.</summary>
    public static string Describe(ISqlCommand command) => command switch
    {
        CreateSchemaCommand c => $"Create schema {c.Schema} if it does not exist",
        CreateTableCommand c => $"Create table {Name(c.Table.Name)} with columns {Columns(c.Table.Columns)}",
        AlterTableCommand c => $"Alter table {Name(c.Table)}: {Changes(c)}",
        CreateOrReplaceViewCommand c => $"Create or replace view {Name(c.View.Name)}",
        CreateOrReplaceProcedureCommand c => $"Create or replace procedure {Name(c.Procedure.Name)}",
        CreateOrReplaceFunctionCommand c => $"Create or replace function {Name(c.Function.Name)}",
        DropObjectCommand c => $"Drop {c.Kind.ToString().ToLowerInvariant()} {Name(c.Name)} if it exists",
        ExecuteProcedureCommand c => $"Run procedure {Name(c.Procedure)}",
        GenerateCreateTableProcedureCommand c =>
            $"Create or replace procedure {Name(c.Procedure)}, which creates table {Name(c.Table.Name)} " +
            $"with columns {Columns(c.Table.Columns)}",
        GenerateDropTableProcedureCommand c =>
            $"Create or replace procedure {Name(c.Procedure)}, which drops table {Name(c.Table)}",
        BatchCommand c => $"Run {c.Flatten().Count} commands as one unit",
        null => throw new ArgumentNullException(nameof(command)),
        _ => command.GetType().Name,
    };

    private static string Name(SqlObjectName name) => $"{name.Schema}.{name.Name}";

    private static string Columns(IEnumerable<SqlColumn> columns) =>
        string.Join(", ", columns.Select(column => column.Name.Name));

    private static string Changes(AlterTableCommand command)
    {
        var parts = new List<string>();
        if (command.AddColumns.Count > 0)
        {
            parts.Add($"add {Columns(command.AddColumns)}");
        }

        if (command.DropColumns.Count > 0)
        {
            parts.Add($"drop {string.Join(", ", command.DropColumns.Select(column => column.Name))}");
        }

        return parts.Count > 0 ? string.Join("; ", parts) : "no changes";
    }
}
