using Npgsql;
using static AbcDb.Engine.Postgres.PostgresSql;

namespace AbcDb.Engine.Postgres;

/// <summary>Runs SQL commands and queries against one PostgreSQL database.</summary>
public sealed partial class PostgresSqlDbController : ISqlDbController, IAsyncDisposable
{
    private const string ProcedureBodyPrefix = "\nBEGIN\n";
    private const string ProcedureBodySuffix = "\nEND\n";

    private const string InvalidTableDefinition = "42P16";
    private const string InvalidFunctionDefinition = "42P13";

    private static readonly string[] TableKinds = ["r", "p"];
    private static readonly string[] ViewKinds = ["v"];

    private readonly NpgsqlDataSource _dataSource;

    public PostgresSqlDbController(string connectionString)
    {
        _dataSource = NpgsqlDataSource.Create(connectionString);
    }

    public ValueTask DisposeAsync() => _dataSource.DisposeAsync();

    public Task ExecuteAsync(ISqlCommand command, CancellationToken cancellationToken = default) => command switch
    {
        null => throw new ArgumentNullException(nameof(command)),
        CreateSchemaCommand c => RunAsync($"CREATE SCHEMA IF NOT EXISTS {Quote(c.Schema)}", cancellationToken),
        CreateTableCommand c => RunAsync(CreateTableSql(c.Table), cancellationToken),
        AlterTableCommand c => AlterTableAsync(c, cancellationToken),
        BatchCommand c => ExecuteBatchAsync(c, cancellationToken),
        CreateOrReplaceViewCommand c => CreateOrReplaceViewAsync(c.View, cancellationToken),
        CreateOrReplaceProcedureCommand c => CreateOrReplaceProcedureAsync(
            c.Procedure.Name, c.Procedure.Parameters, c.Procedure.Definition, cancellationToken),
        CreateOrReplaceFunctionCommand c => CreateOrReplaceFunctionAsync(c.Function, cancellationToken),
        DropObjectCommand c => RunAsync($"DROP {KindKeyword(c.Kind)} IF EXISTS {Quote(c.Name)}", cancellationToken),
        ExecuteProcedureCommand c => RunAsync($"CALL {Quote(c.Procedure)}()", cancellationToken),
        GenerateCreateTableProcedureCommand c => CreateOrReplaceProcedureAsync(
            c.Procedure, [], CreateTableSql(c.Table), cancellationToken),
        GenerateDropTableProcedureCommand c => CreateOrReplaceProcedureAsync(
            c.Procedure, [], $"DROP TABLE IF EXISTS {Quote(c.Table)}", cancellationToken),
        _ => throw new NotSupportedException(
            $"The PostgreSQL engine does not support the command '{command.GetType().Name}'."),
    };

    public async Task<TResult> QueryAsync<TResult>(
        ISqlQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        object? result = query switch
        {
            null => throw new ArgumentNullException(nameof(query)),
            SchemaExistsQuery q => await SchemaExistsAsync(q.Schema, cancellationToken),
            ObjectExistsQuery q => await ObjectExistsAsync(q.Name, q.Kind, cancellationToken),
            GetTableQuery q => await GetTableAsync(q.Name, cancellationToken),
            GetViewQuery q => await GetViewAsync(q.Name, cancellationToken),
            GetProcedureQuery q => await GetProcedureAsync(q.Name, cancellationToken),
            GetFunctionQuery q => await GetFunctionAsync(q.Name, cancellationToken),
            GetViewDependenciesQuery q => await GetViewDependenciesAsync(q.View, cancellationToken),
            GetRowsQuery q => await GetRowsAsync(q, cancellationToken),
            GetQueryColumnsQuery q => await GetQueryColumnsAsync(q.Sql, cancellationToken),
            PreviewBatchQuery q => (await RunBatchAsync(q.Commands, commit: false, cancellationToken)).Preview,
            _ => throw new NotSupportedException(
                $"The PostgreSQL engine does not support the query '{query.GetType().Name}'."),
        };

        return (TResult)result!;
    }

    // Commands

    private static string KindKeyword(SqlObjectKind kind) => kind switch
    {
        SqlObjectKind.Table => "TABLE",
        SqlObjectKind.View => "VIEW",
        SqlObjectKind.Procedure => "PROCEDURE",
        SqlObjectKind.Function => "FUNCTION",
        _ => throw new NotSupportedException($"The PostgreSQL engine does not support object kind '{kind}'."),
    };

    private static string CreateTableSql(SqlTable table)
    {
        if (table.Columns.Count == 0)
        {
            throw new ArgumentException($"Table {table.Name.Schema}.{table.Name.Name} has no columns.");
        }

        var parts = table.Columns
            .Select(column =>
                $"{Quote(column.Name)} {TypeName(column.DataKind)}{(column.IsNullable ? "" : " NOT NULL")}")
            .ToList();

        if (table.KeyColumns.Count > 0)
        {
            parts.Add($"PRIMARY KEY ({string.Join(", ", table.KeyColumns.Select(Quote))})");
        }

        return $"CREATE TABLE {Quote(table.Name)} ({string.Join(", ", parts)})";
    }

    private static string ParameterList(IReadOnlyList<SqlRoutineParameter> parameters) =>
        string.Join(", ", parameters.Select(parameter => $"{Quote(parameter.Name)} {TypeName(parameter.DataKind)}"));

    private async Task CreateOrReplaceViewAsync(SqlView view, CancellationToken cancellationToken)
    {
        var name = Quote(view.Name);
        // PostgreSQL only replaces a view in place when the existing columns keep their names,
        // types, and order. Otherwise the view has to be dropped and created again.
        var replace = $"CREATE OR REPLACE VIEW {name} AS {view.Definition}";
        if (!await TryRunAsync(replace, InvalidTableDefinition, cancellationToken))
        {
            await RunInTransactionAsync(
                [$"DROP VIEW {name}", $"CREATE VIEW {name} AS {view.Definition}"], cancellationToken);
        }
    }

    private Task CreateOrReplaceProcedureAsync(
        SqlObjectName name,
        IReadOnlyList<SqlRoutineParameter> parameters,
        string body,
        CancellationToken cancellationToken)
    {
        var statements = body.Trim();
        if (statements.Length > 0 && !statements.EndsWith(';'))
        {
            statements += ";";
        }

        var wrapped = $"{ProcedureBodyPrefix}{statements}{ProcedureBodySuffix}";
        var tag = DollarTag(wrapped);
        return RunAsync(
            $"CREATE OR REPLACE PROCEDURE {Quote(name)}({ParameterList(parameters)}) " +
            $"LANGUAGE plpgsql AS {tag}{wrapped}{tag}",
            cancellationToken);
    }

    private async Task CreateOrReplaceFunctionAsync(SqlFunction function, CancellationToken cancellationToken)
    {
        string returns;
        if (function.ReturnColumns.Count > 0)
        {
            var columns = function.ReturnColumns
                .Select(column => $"{Quote(column.Name)} {TypeName(column.DataKind)}");
            returns = $"TABLE ({string.Join(", ", columns)})";
        }
        else if (function.ReturnKind is { } kind)
        {
            returns = TypeName(kind);
        }
        else
        {
            throw new ArgumentException(
                $"Function {function.Name.Schema}.{function.Name.Name} needs a return kind or return columns.");
        }

        var name = Quote(function.Name);
        var tag = DollarTag(function.Definition);
        var create =
            $"FUNCTION {name}({ParameterList(function.Parameters)}) RETURNS {returns} " +
            $"LANGUAGE sql AS {tag}{function.Definition}{tag}";

        // PostgreSQL cannot change a function's return type in place.
        if (!await TryRunAsync($"CREATE OR REPLACE {create}", InvalidFunctionDefinition, cancellationToken))
        {
            await RunInTransactionAsync([$"DROP FUNCTION {name}", $"CREATE {create}"], cancellationToken);
        }
    }

    private async Task AlterTableAsync(AlterTableCommand command, CancellationToken cancellationToken)
    {
        if (command.AddColumns.Count == 0 && command.DropColumns.Count == 0)
        {
            return;
        }

        var label = $"{command.Table.Schema}.{command.Table.Name}";
        var table = await GetTableAsync(command.Table, cancellationToken)
            ?? throw new InvalidOperationException($"Cannot alter table {label} because it does not exist.");
        var existing = table.Columns.Select(column => column.Name).ToHashSet();

        var repeated = command.AddColumns
            .Where(column => existing.Contains(column.Name))
            .Concat(command.AddColumns.GroupBy(column => column.Name).Where(group => group.Count() > 1).Select(group => group.First()))
            .ToList();
        if (repeated.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot add columns to {label} that it already has or that are listed twice: " +
                $"{string.Join(", ", repeated.Select(column => column.Name.Name))}.");
        }

        var missing = command.DropColumns.Where(column => !existing.Contains(column)).ToList();
        if (missing.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot drop columns that {label} does not have: " +
                $"{string.Join(", ", missing.Select(column => column.Name))}.");
        }

        var keys = command.DropColumns.Where(table.KeyColumns.Contains).ToList();
        if (keys.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot drop key columns of {label}: {string.Join(", ", keys.Select(column => column.Name))}.");
        }

        // An added column always allows null: the rows already there have no value for it.
        // One statement, so every change is applied or none is.
        var changes = command.AddColumns
            .Select(column => $"ADD COLUMN {Quote(column.Name)} {TypeName(column.DataKind)}")
            .Concat(command.DropColumns.Distinct().Select(column => $"DROP COLUMN {Quote(column)}"));
        await RunAsync($"ALTER TABLE {Quote(command.Table)} {string.Join(", ", changes)}", cancellationToken);
    }

    // Queries

    private async Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            "SELECT 1 FROM pg_namespace WHERE nspname = @schema",
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", schema));
        return rows.Count > 0;
    }

    private async Task<bool> ObjectExistsAsync(
        SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken)
    {
        var (sql, kinds) = kind switch
        {
            SqlObjectKind.Table => (RelationExistsSql, TableKinds),
            SqlObjectKind.View => (RelationExistsSql, ViewKinds),
            SqlObjectKind.Procedure => (RoutineExistsSql, new[] { "p" }),
            SqlObjectKind.Function => (RoutineExistsSql, new[] { "f" }),
            _ => throw new NotSupportedException($"The PostgreSQL engine does not support object kind '{kind}'."),
        };

        var rows = await ReadAsync(
            sql,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("kinds", kinds));
        return rows.Count > 0;
    }

    private const string RelationExistsSql =
        """
        SELECT 1
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = @schema AND c.relname = @name AND c.relkind::text = ANY (@kinds)
        """;

    private const string RoutineExistsSql =
        """
        SELECT 1
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = @schema AND p.proname = @name AND p.prokind::text = ANY (@kinds)
        """;

    private async Task<SqlTable?> GetTableAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        if (!await ObjectExistsAsync(name, SqlObjectKind.Table, cancellationToken))
        {
            return null;
        }

        return new SqlTable
        {
            Name = name,
            Columns = await GetColumnsAsync(name, TableKinds, cancellationToken),
            KeyColumns = await GetKeyColumnsAsync(name, cancellationToken),
        };
    }

    private async Task<SqlView?> GetViewAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var definitions = await ReadAsync(
            """
            SELECT pg_get_viewdef(c.oid, true)
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @schema AND c.relname = @name AND c.relkind = 'v'
            """,
            reader => reader.GetString(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        if (definitions.Count == 0)
        {
            return null;
        }

        return new SqlView
        {
            Name = name,
            Definition = definitions[0],
            Columns = await GetColumnsAsync(name, ViewKinds, cancellationToken),
        };
    }

    /// <summary>The primary key columns of a table in key order. Empty for a view or a table with no key.</summary>
    private Task<List<SqlColumnName>> GetKeyColumnsAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT a.attname::text
            FROM pg_index i
            JOIN pg_class c ON c.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            CROSS JOIN LATERAL unnest(i.indkey::int2[]) WITH ORDINALITY AS k (attnum, position)
            JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum = k.attnum
            WHERE i.indisprimary AND n.nspname = @schema AND c.relname = @name
            ORDER BY k.position
            """,
            reader => new SqlColumnName(reader.GetString(0)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    /// <summary>A column as the system catalog describes it, before its type is mapped to a data kind.</summary>
    private sealed record CatalogColumn(string Name, string TypeName, bool IsNullable);

    private static SqlColumn ToColumn(SqlObjectName owner, CatalogColumn column) => new()
    {
        Name = new SqlColumnName(column.Name),
        DataKind = DataKindOf(column.TypeName, $"Column {owner.Schema}.{owner.Name}.{column.Name}"),
        IsNullable = column.IsNullable,
    };

    private async Task<List<SqlColumn>> GetColumnsAsync(
        SqlObjectName name, string[] relationKinds, CancellationToken cancellationToken)
    {
        var columns = await GetCatalogColumnsAsync(name, relationKinds, cancellationToken);
        return columns.Select(column => ToColumn(name, column)).ToList();
    }

    private Task<List<CatalogColumn>> GetCatalogColumnsAsync(
        SqlObjectName name, string[] relationKinds, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT a.attname::text, t.typname::text, a.attnotnull
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid
            JOIN pg_namespace n ON n.oid = c.relnamespace
            JOIN pg_type t ON t.oid = a.atttypid
            WHERE n.nspname = @schema AND c.relname = @name AND c.relkind::text = ANY (@kinds)
              AND a.attnum > 0 AND NOT a.attisdropped
            ORDER BY a.attnum
            """,
            reader => new CatalogColumn(reader.GetString(0), reader.GetString(1), !reader.GetBoolean(2)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("kinds", relationKinds));
    }

    private Task<List<SqlObjectName>> GetViewDependenciesAsync(
        SqlObjectName view, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT rn.nspname::text, rc.relname::text
            FROM pg_class v
            JOIN pg_namespace vn ON vn.oid = v.relnamespace
            JOIN pg_rewrite r ON r.ev_class = v.oid
            JOIN pg_depend d ON d.classid = 'pg_rewrite'::regclass AND d.objid = r.oid
                            AND d.refclassid = 'pg_class'::regclass
            JOIN pg_class rc ON rc.oid = d.refobjid
            JOIN pg_namespace rn ON rn.oid = rc.relnamespace
            WHERE vn.nspname = @schema AND v.relname = @name AND v.relkind = 'v' AND rc.oid <> v.oid
            UNION
            SELECT pn.nspname::text, p.proname::text
            FROM pg_class v
            JOIN pg_namespace vn ON vn.oid = v.relnamespace
            JOIN pg_rewrite r ON r.ev_class = v.oid
            JOIN pg_depend d ON d.classid = 'pg_rewrite'::regclass AND d.objid = r.oid
                            AND d.refclassid = 'pg_proc'::regclass
            JOIN pg_proc p ON p.oid = d.refobjid
            JOIN pg_namespace pn ON pn.oid = p.pronamespace
            WHERE vn.nspname = @schema AND v.relname = @name AND v.relkind = 'v'
            ORDER BY 1, 2
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", view.Schema),
            ("name", view.Name));
    }

    private async Task<SqlProcedure?> GetProcedureAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var routine = await GetRoutineAsync(name, "p", cancellationToken);
        if (routine is null)
        {
            return null;
        }

        // Strip the BEGIN/END wrapper that CreateOrReplaceProcedureAsync adds, so the
        // definition reads back as the statements that were passed in.
        var body = routine.Source;
        if (body.StartsWith(ProcedureBodyPrefix, StringComparison.Ordinal)
            && body.EndsWith(ProcedureBodySuffix, StringComparison.Ordinal)
            && body.Length >= ProcedureBodyPrefix.Length + ProcedureBodySuffix.Length)
        {
            body = body[ProcedureBodyPrefix.Length..^ProcedureBodySuffix.Length];
        }

        return new SqlProcedure { Name = name, Parameters = routine.Parameters, Definition = body };
    }

    private async Task<SqlFunction?> GetFunctionAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var routine = await GetRoutineAsync(name, "f", cancellationToken);
        if (routine is null)
        {
            return null;
        }

        var returnsRows = routine.ReturnColumns.Count > 0;
        return new SqlFunction
        {
            Name = name,
            Parameters = routine.Parameters,
            ReturnColumns = routine.ReturnColumns,
            ReturnKind = returnsRows || routine.ReturnType == "void"
                ? null
                : DataKindOf(routine.ReturnType, $"The return value of {name.Schema}.{name.Name}"),
            Definition = routine.Source,
        };
    }

    private sealed record Routine(
        string Source,
        string ReturnType,
        List<SqlRoutineParameter> Parameters,
        List<SqlColumn> ReturnColumns);

    private async Task<Routine?> GetRoutineAsync(
        SqlObjectName name, string routineKind, CancellationToken cancellationToken)
    {
        var owner = $"{name.Schema}.{name.Name}";
        var routines = await ReadAsync(
            """
            SELECT p.prosrc,
                   rt.typname::text,
                   COALESCE(p.proargnames, ARRAY[]::text[]),
                   COALESCE(p.proargmodes::text[], ARRAY[]::text[]),
                   ARRAY(
                       SELECT t.typname::text
                       FROM unnest(COALESCE(p.proallargtypes, p.proargtypes::oid[]))
                            WITH ORDINALITY AS a (type_oid, position)
                       JOIN pg_type t ON t.oid = a.type_oid
                       ORDER BY a.position)
            FROM pg_proc p
            JOIN pg_namespace n ON n.oid = p.pronamespace
            JOIN pg_type rt ON rt.oid = p.prorettype
            WHERE n.nspname = @schema AND p.proname = @name AND p.prokind::text = @kind
            """,
            reader =>
            {
                var argumentNames = reader.GetFieldValue<string[]>(2);
                var argumentModes = reader.GetFieldValue<string[]>(3);
                var argumentTypes = reader.GetFieldValue<string[]>(4);

                var parameters = new List<SqlRoutineParameter>();
                var returnColumns = new List<SqlColumn>();
                for (var i = 0; i < argumentTypes.Length; i++)
                {
                    var argument = i < argumentNames.Length && argumentNames[i].Length > 0
                        ? argumentNames[i]
                        : $"arg{i + 1}";
                    var kind = DataKindOf(argumentTypes[i], $"Argument {argument} of {owner}");
                    var mode = i < argumentModes.Length ? argumentModes[i] : "i";

                    switch (mode)
                    {
                        case "i":
                            parameters.Add(new SqlRoutineParameter { Name = argument, DataKind = kind });
                            break;
                        case "t":
                            returnColumns.Add(new SqlColumn { Name = new SqlColumnName(argument), DataKind = kind });
                            break;
                        default:
                            throw new NotSupportedException(
                                $"Argument {argument} of {owner} is an OUT, INOUT, or VARIADIC argument, " +
                                "which ABCDb does not support.");
                    }
                }

                return new Routine(reader.GetString(0), reader.GetString(1), parameters, returnColumns);
            },
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("kind", routineKind));

        return routines.Count switch
        {
            0 => null,
            1 => routines[0],
            _ => throw new NotSupportedException(
                $"{owner} has {routines.Count} overloads. ABCDb expects one routine per name."),
        };
    }

    // Database access

    private async Task RunAsync(string sql, CancellationToken cancellationToken)
    {
        if (_session.Value is { } session)
        {
            session.Statements.Add(sql);
            await using var batched = new NpgsqlCommand(sql, session.Connection, session.Transaction);
            await batched.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var command = _dataSource.CreateCommand(sql);
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task RunInTransactionAsync(IReadOnlyList<string> statements, CancellationToken cancellationToken)
    {
        if (_session.Value is not null)
        {
            // A batch already runs in a transaction.
            foreach (var sql in statements)
            {
                await RunAsync(sql, cancellationToken);
            }

            return;
        }

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        foreach (var sql in statements)
        {
            await using var command = new NpgsqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<List<T>> ReadAsync<T>(
        string sql,
        Func<NpgsqlDataReader, T> map,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        // Inside a batch, reads use the batch's transaction so they see its uncommitted changes.
        await using var command = _session.Value is { } session
            ? new NpgsqlCommand(sql, session.Connection, session.Transaction)
            : _dataSource.CreateCommand(sql);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue(name, value);
        }

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        var rows = new List<T>();
        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(map(reader));
        }

        return rows;
    }
}
