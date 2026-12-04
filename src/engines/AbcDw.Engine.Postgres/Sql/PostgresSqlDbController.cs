using Npgsql;
using static AbcDw.Engine.Postgres.PostgresSql;

namespace AbcDw.Engine.Postgres;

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
        CreateTableCommand c => CreateTableAsync(c.Table, cancellationToken),
        AlterTableCommand c => AlterTableAsync(c, cancellationToken),
        InsertRowsCommand c => InsertRowsAsync(c, cancellationToken),
        UpsertRowsCommand c => UpsertRowsAsync(c, cancellationToken),
        UpdateRowsCommand c => UpdateRowsAsync(c, cancellationToken),
        DeleteRowsCommand c => DeleteRowsAsync(c, cancellationToken),
        CreateIndexCommand c => CreateIndexAsync(c, cancellationToken),
        DropIndexCommand c => DropIndexAsync(c, cancellationToken),
        CreateForeignKeyCommand c => CreateForeignKeyAsync(c, cancellationToken),
        DropForeignKeyCommand c => DropForeignKeyAsync(c, cancellationToken),
        BatchCommand c => ExecuteBatchAsync(c, cancellationToken),
        CreateOrReplaceViewCommand c => CreateOrReplaceViewAsync(c.View, cancellationToken),
        CreateOrReplaceProcedureCommand c => CreateOrReplaceProcedureAsync(
            c.Procedure.Name, c.Procedure.Parameters, c.Procedure.Definition, cancellationToken),
        CreateOrReplaceFunctionCommand c => CreateOrReplaceFunctionAsync(c.Function, cancellationToken),
        CreateOrReplaceTriggerCommand c => CreateOrReplaceTriggerAsync(c.Trigger, cancellationToken),
        DropObjectCommand c => DropObjectAsync(c, cancellationToken),
        ExecuteProcedureCommand c => RunAsync($"CALL {Quote(c.Procedure)}()", cancellationToken),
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
            GetIndexQuery q => (await GetIndexesAsync(q.Table, cancellationToken))
                .FirstOrDefault(index => index.Name == q.Index),
            GetForeignKeyQuery q => (await GetForeignKeysAsync(q.Table, cancellationToken))
                .FirstOrDefault(foreignKey => foreignKey.Name == q.ForeignKey),
            GetReferencingForeignKeysQuery q => await GetReferencingForeignKeysAsync(q.Table, cancellationToken),
            GetViewQuery q => await GetViewAsync(q.Name, cancellationToken),
            GetProcedureQuery q => await GetProcedureAsync(q.Name, cancellationToken),
            GetFunctionQuery q => await GetFunctionAsync(q.Name, cancellationToken),
            GetTriggerQuery q => await GetTriggerAsync(q.Name, cancellationToken),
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

    private async Task CreateTableAsync(SqlTable table, CancellationToken cancellationToken)
    {
        var statements = CreateTableStatements(table);
        await CheckForeignKeysAsync(table, cancellationToken);
        await RunInTransactionAsync(statements, cancellationToken);
    }

    /// <summary>Checks each foreign key of a table against the table it refers to.</summary>
    private async Task CheckForeignKeysAsync(SqlTable table, CancellationToken cancellationToken)
    {
        foreach (var foreignKey in table.ForeignKeys)
        {
            var referenced = foreignKey.ReferencedTable == table.Name
                ? table
                : await GetTableAsync(foreignKey.ReferencedTable, cancellationToken)
                    ?? throw new InvalidOperationException(
                        $"Foreign key '{foreignKey.Name}' on {table.Name.Schema}.{table.Name.Name} refers to table " +
                        $"{foreignKey.ReferencedTable.Schema}.{foreignKey.ReferencedTable.Name}, which does not exist.");
            SqlForeignKeyRules.CheckReference(table, foreignKey, referenced);
        }

        await SqlForeignKeyRules.CheckCascadePathsAsync(table, name => GetTableAsync(name, cancellationToken));
    }

    /// <summary>The statements that create a table and then each of its indexes.</summary>
    private static List<string> CreateTableStatements(SqlTable table)
    {
        if (table.Columns.Count == 0)
        {
            throw new ArgumentException($"Table {table.Name.Schema}.{table.Name.Name} has no columns.");
        }

        SqlIndexRules.Check(table);
        SqlForeignKeyRules.Check(table);

        var parts = table.Columns
            .Select(column =>
                $"{Quote(column.Name)} {TypeName(column.DataKind)}{(column.IsNullable ? "" : " NOT NULL")}")
            .ToList();

        if (table.KeyColumns.Count > 0)
        {
            parts.Add($"PRIMARY KEY ({string.Join(", ", table.KeyColumns.Select(Quote))})");
        }

        parts.AddRange(table.ForeignKeys.Select(ForeignKeySql));

        var statements = new List<string> { $"CREATE TABLE {Quote(table.Name)} ({string.Join(", ", parts)})" };
        statements.AddRange(table.Indexes.Select(index => CreateIndexSql(table.Name, index)));
        return statements;
    }

    /// <summary>The constraint clause for a foreign key, as used when creating or altering a table.</summary>
    private static string ForeignKeySql(SqlForeignKey foreignKey) =>
        $"CONSTRAINT {Quote(foreignKey.Name)} FOREIGN KEY ({string.Join(", ", foreignKey.Columns.Select(Quote))}) " +
        $"REFERENCES {Quote(foreignKey.ReferencedTable)} " +
        $"({string.Join(", ", foreignKey.ReferencedColumns.Select(Quote))})" +
        (foreignKey.OnDelete is SqlForeignKeyAction.Cascade ? " ON DELETE CASCADE" : "");

    private static string CreateIndexSql(SqlObjectName table, SqlIndex index)
    {
        // PostgreSQL puts null last by default. Null sorts as the smallest value in ABCDw, and
        // the index only serves a sort when it is declared with the same null order.
        var keys = index.KeyColumns.Select(key =>
            $"{Quote(key.Column)} {(key.Descending ? "DESC NULLS LAST" : "ASC NULLS FIRST")}");
        var include = index.IncludedColumns.Count > 0
            ? $" INCLUDE ({string.Join(", ", index.IncludedColumns.Select(Quote))})"
            : "";
        // By default PostgreSQL lets a unique index hold any number of rows with a null key.
        var unique = index.IsUnique ? " NULLS NOT DISTINCT" : "";

        return $"CREATE {(index.IsUnique ? "UNIQUE " : "")}INDEX {Quote(index.Name)} ON {Quote(table)} " +
               $"({string.Join(", ", keys)}){include}{unique}";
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

        // Engines disagree on what dropping such a column does: one refuses, another silently
        // drops the index or foreign key with it. So it is refused everywhere.
        var inUse = table.Indexes
            .SelectMany(index => index.KeyColumns.Select(key => key.Column).Concat(index.IncludedColumns))
            .Concat(table.ForeignKeys.SelectMany(foreignKey => foreignKey.Columns))
            .ToHashSet();
        var used = command.DropColumns.Where(inUse.Contains).ToList();
        if (used.Count > 0)
        {
            throw new InvalidOperationException(
                $"Cannot drop columns of {label} that an index or foreign key uses: " +
                $"{string.Join(", ", used.Select(column => column.Name))}.");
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
        if (kind is SqlObjectKind.Trigger)
        {
            return await TriggerExistsAsync(name, cancellationToken);
        }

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
          AND p.prorettype <> 'trigger'::regtype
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
            Indexes = await GetIndexesAsync(name, cancellationToken),
            ForeignKeys = await GetForeignKeysAsync(name, cancellationToken),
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

    /// <summary>One column of a foreign key, as the system catalog describes it.</summary>
    private sealed record CatalogForeignKeyColumn(
        string ForeignKey, SqlObjectName ReferencedTable, string Column, string ReferencedColumn, bool Cascades);

    /// <summary>
    /// The foreign keys of a table in name order, leaving out the ones <see cref="SqlForeignKey"/>
    /// cannot describe.
    /// </summary>
    private async Task<List<SqlForeignKey>> GetForeignKeysAsync(
        SqlObjectName name, CancellationToken cancellationToken)
    {
        // Left out here: foreign keys that do anything on delete but refuse or cascade, that do
        // anything at all on update, are deferrable, are not yet validated, or match composite
        // keys in a way other than the default.
        var columns = await ReadAsync(
            """
            SELECT con.conname::text, rn.nspname::text, rt.relname::text, a.attname::text, ra.attname::text,
                   con.confdeltype = 'c'
            FROM pg_constraint con
            JOIN pg_class t ON t.oid = con.conrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class rt ON rt.oid = con.confrelid
            JOIN pg_namespace rn ON rn.oid = rt.relnamespace
            CROSS JOIN LATERAL unnest(con.conkey, con.confkey)
                       WITH ORDINALITY AS k (attnum, referenced_attnum, position)
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
            JOIN pg_attribute ra ON ra.attrelid = rt.oid AND ra.attnum = k.referenced_attnum
            WHERE n.nspname = @schema AND t.relname = @name AND con.contype = 'f'
              AND con.confdeltype IN ('a', 'c') AND con.confupdtype = 'a' AND con.confmatchtype = 's'
              AND con.convalidated AND NOT con.condeferrable
            ORDER BY con.conname, k.position
            """,
            reader => new CatalogForeignKeyColumn(
                reader.GetString(0),
                new SqlObjectName(reader.GetString(1), reader.GetString(2)),
                reader.GetString(3),
                reader.GetString(4),
                reader.GetBoolean(5)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        return columns
            .GroupBy(column => column.ForeignKey)
            .Select(foreignKey => new SqlForeignKey
            {
                Name = foreignKey.Key,
                Columns = foreignKey.Select(column => new SqlColumnName(column.Column)).ToList(),
                ReferencedTable = foreignKey.First().ReferencedTable,
                ReferencedColumns = foreignKey.Select(column => new SqlColumnName(column.ReferencedColumn)).ToList(),
                OnDelete = foreignKey.First().Cascades ? SqlForeignKeyAction.Cascade : SqlForeignKeyAction.NoAction,
            })
            .OrderBy(foreignKey => foreignKey.Name, StringComparer.Ordinal)
            .ToList();
    }

    /// <summary>One column of an index, as the system catalog describes it.</summary>
    private sealed record CatalogIndexColumn(
        string Index, bool IsUnique, bool NullsNotDistinct, string Column, bool IsKey, int Options);

    private const int DescendingOption = 1;
    private const int NullsFirstOption = 2;

    /// <summary>
    /// The secondary indexes of a table in name order, leaving out the ones <see cref="SqlIndex"/>
    /// cannot describe.
    /// </summary>
    private async Task<List<SqlIndex>> GetIndexesAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        // Left out here: the key's index, indexes that back a constraint, partial and expression
        // indexes, and every kind of index other than a B-tree.
        var columns = await ReadAsync(
            """
            SELECT ic.relname::text, i.indisunique, i.indnullsnotdistinct, a.attname::text,
                   k.position <= i.indnkeyatts, COALESCE(k.options, 0)::int
            FROM pg_index i
            JOIN pg_class t ON t.oid = i.indrelid
            JOIN pg_namespace n ON n.oid = t.relnamespace
            JOIN pg_class ic ON ic.oid = i.indexrelid
            JOIN pg_am am ON am.oid = ic.relam
            CROSS JOIN LATERAL unnest(i.indkey::int2[], i.indoption::int2[])
                       WITH ORDINALITY AS k (attnum, options, position)
            JOIN pg_attribute a ON a.attrelid = t.oid AND a.attnum = k.attnum
            WHERE n.nspname = @schema AND t.relname = @name
              AND am.amname = 'btree' AND i.indisvalid AND NOT i.indisprimary
              AND i.indpred IS NULL AND i.indexprs IS NULL
              AND NOT EXISTS (
                  -- A foreign key also names the unique index it refers to, which is still an index.
                  SELECT 1 FROM pg_constraint con WHERE con.conindid = i.indexrelid AND con.contype <> 'f')
            ORDER BY ic.relname, k.position
            """,
            reader => new CatalogIndexColumn(
                reader.GetString(0), reader.GetBoolean(1), reader.GetBoolean(2),
                reader.GetString(3), reader.GetBoolean(4), reader.GetInt32(5)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        return columns
            .GroupBy(column => column.Index)
            // Also left out: an index whose null order, or whose treatment of null in a unique
            // key, differs from the one ABCDw declares.
            .Where(index => index.All(column =>
                (!column.IsKey || IsDescending(column) != NullsFirst(column))
                && (!column.IsUnique || column.NullsNotDistinct)))
            .Select(index => new SqlIndex
            {
                Name = index.Key,
                KeyColumns = index.Where(column => column.IsKey)
                    .Select(column => new SqlSort(new SqlColumnName(column.Column), IsDescending(column)))
                    .ToList(),
                IncludedColumns = index.Where(column => !column.IsKey)
                    .Select(column => new SqlColumnName(column.Column))
                    .ToList(),
                IsUnique = index.First().IsUnique,
            })
            .OrderBy(index => index.Name, StringComparer.Ordinal)
            .ToList();

        static bool IsDescending(CatalogIndexColumn column) => (column.Options & DescendingOption) != 0;
        static bool NullsFirst(CatalogIndexColumn column) => (column.Options & NullsFirstOption) != 0;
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
              AND p.prorettype <> 'trigger'::regtype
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
                                "which ABCDw does not support.");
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
                $"{owner} has {routines.Count} overloads. ABCDw expects one routine per name."),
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
