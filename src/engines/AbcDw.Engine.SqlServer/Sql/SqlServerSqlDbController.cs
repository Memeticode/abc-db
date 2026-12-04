using Microsoft.Data.SqlClient;
using static AbcDw.Engine.SqlServer.SqlServerSql;

namespace AbcDw.Engine.SqlServer;

/// <summary>Runs SQL commands and queries against one SQL Server database.</summary>
/// <remarks>Requires SQL Server 2025 or later, for the native <c>json</c> column type.</remarks>
public sealed partial class SqlServerSqlDbController : ISqlDbController
{
    // Routine and view definitions are stored by SQL Server as the full CREATE statement.
    // These markers let the engine recover the body that was passed in.
    private const string BodyStart = "\nAS\n";
    private const string ProcedureOpen = "BEGIN\n";
    private const string ProcedureClose = "\nEND\n";
    private const string TableFunctionOpen = "RETURN (\n";
    private const string TableFunctionClose = "\n)\n";
    private const string ScalarFunctionOpen = "BEGIN\nRETURN (\n";
    private const string ScalarFunctionClose = "\n)\nEND\n";

    /// <summary>The object exists but with a type that ALTER cannot convert, such as scalar to table function.</summary>
    private const int IncompatibleObjectType = 2010;

    private static readonly string[] TableTypes = ["U"];
    private static readonly string[] ViewTypes = ["V"];
    private static readonly string[] ProcedureTypes = ["P"];
    private static readonly string[] FunctionTypes = ["FN", "IF", "TF"];
    private static readonly string[] TableFunctionTypes = ["IF", "TF"];

    private readonly string _connectionString;

    public SqlServerSqlDbController(string connectionString)
    {
        _connectionString = connectionString;
    }

    public Task ExecuteAsync(ISqlCommand command, CancellationToken cancellationToken = default) => command switch
    {
        null => throw new ArgumentNullException(nameof(command)),
        CreateSchemaCommand c => RunAsync(
            // CREATE SCHEMA must be the only statement in its batch, so it runs through EXEC.
            $"IF SCHEMA_ID(N'{Unquoted(c.Schema)}') IS NULL EXEC(N'CREATE SCHEMA {Quote(c.Schema)}')",
            cancellationToken),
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
        CreateOrReplaceViewCommand c => RunAsync(
            $"CREATE OR ALTER VIEW {Quote(c.View.Name)}{BodyStart}{c.View.Definition}", cancellationToken),
        CreateOrReplaceProcedureCommand c => CreateOrReplaceProcedureAsync(
            c.Procedure.Name, c.Procedure.Parameters, c.Procedure.Definition, cancellationToken),
        CreateOrReplaceFunctionCommand c => CreateOrReplaceFunctionAsync(c.Function, cancellationToken),
        CreateOrReplaceTriggerCommand c => CreateOrReplaceTriggerAsync(c.Trigger, cancellationToken),
        DropObjectCommand c => RunAsync($"DROP {KindKeyword(c.Kind)} IF EXISTS {Quote(c.Name)}", cancellationToken),
        ExecuteProcedureCommand c => RunAsync($"EXEC {Quote(c.Procedure)}", cancellationToken),
        _ => throw new NotSupportedException(
            $"The SQL Server engine does not support the command '{command.GetType().Name}'."),
    };

    public async Task<TResult> QueryAsync<TResult>(
        ISqlQuery<TResult> query, CancellationToken cancellationToken = default)
    {
        object? result = query switch
        {
            null => throw new ArgumentNullException(nameof(query)),
            SchemaExistsQuery q => await SchemaExistsAsync(q.Schema, cancellationToken),
            ObjectExistsQuery q => await ObjectExistsAsync(q.Name, TypesOf(q.Kind), cancellationToken),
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
                $"The SQL Server engine does not support the query '{query.GetType().Name}'."),
        };

        return (TResult)result!;
    }

    // Commands

    /// <summary>Checks the identifier and returns it without brackets, for use inside a string literal.</summary>
    private static string Unquoted(string identifier) => Quote(identifier)[1..^1];

    private static string KindKeyword(SqlObjectKind kind) => kind switch
    {
        SqlObjectKind.Table => "TABLE",
        SqlObjectKind.View => "VIEW",
        SqlObjectKind.Procedure => "PROCEDURE",
        SqlObjectKind.Function => "FUNCTION",
        SqlObjectKind.Trigger => "TRIGGER",
        _ => throw new NotSupportedException($"The SQL Server engine does not support object kind '{kind}'."),
    };

    private static string[] TypesOf(SqlObjectKind kind) => kind switch
    {
        SqlObjectKind.Table => TableTypes,
        SqlObjectKind.View => ViewTypes,
        SqlObjectKind.Procedure => ProcedureTypes,
        SqlObjectKind.Function => FunctionTypes,
        SqlObjectKind.Trigger => TriggerTypes,
        _ => throw new NotSupportedException($"The SQL Server engine does not support object kind '{kind}'."),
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

        // A column an index is ordered by needs an indexable size, just like a key column. So does
        // a foreign key column: SQL Server wants it to be the same size as the column it refers
        // to, which is itself part of a key or a unique index.
        var indexed = table.Indexes
            .SelectMany(index => index.KeyColumns.Select(key => key.Column))
            .Concat(table.ForeignKeys.SelectMany(foreignKey => foreignKey.Columns))
            .Concat(table.KeyColumns)
            .ToHashSet();

        var parts = table.Columns
            .Select(column =>
            {
                var isKey = table.KeyColumns.Contains(column.Name);
                var type = TypeName(column.DataKind, indexed.Contains(column.Name));
                return $"{Quote(column.Name)} {type} {(column.IsNullable && !isKey ? "NULL" : "NOT NULL")}";
            })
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
        // SQL Server already sorts null as the smallest value and counts null as a value in a unique index.
        var keys = index.KeyColumns.Select(key => $"{Quote(key.Column)} {(key.Descending ? "DESC" : "ASC")}");
        var include = index.IncludedColumns.Count > 0
            ? $" INCLUDE ({string.Join(", ", index.IncludedColumns.Select(Quote))})"
            : "";

        return $"CREATE {(index.IsUnique ? "UNIQUE " : "")}NONCLUSTERED INDEX {Quote(index.Name)} " +
               $"ON {Quote(table)} ({string.Join(", ", keys)}){include}";
    }

    private static string ParameterList(IReadOnlyList<SqlRoutineParameter> parameters) => string.Join(
        ", ", parameters.Select(parameter => $"@{Unquoted(parameter.Name)} {TypeName(parameter.DataKind)}"));

    private Task CreateOrReplaceProcedureAsync(
        SqlObjectName name,
        IReadOnlyList<SqlRoutineParameter> parameters,
        string body,
        CancellationToken cancellationToken)
    {
        return RunAsync(
            $"CREATE OR ALTER PROCEDURE {Quote(name)} {ParameterList(parameters)}" +
            $"{BodyStart}{ProcedureOpen}{body.Trim()}{ProcedureClose}",
            cancellationToken);
    }

    private async Task CreateOrReplaceFunctionAsync(SqlFunction function, CancellationToken cancellationToken)
    {
        string returns, open, close;
        if (function.ReturnColumns.Count > 0)
        {
            // An inline table function. SQL Server takes the column names and types from the query.
            (returns, open, close) = ("TABLE", TableFunctionOpen, TableFunctionClose);
        }
        else if (function.ReturnKind is { } kind)
        {
            (returns, open, close) = (TypeName(kind), ScalarFunctionOpen, ScalarFunctionClose);
        }
        else
        {
            throw new ArgumentException(
                $"Function {function.Name.Schema}.{function.Name.Name} needs a return kind or return columns.");
        }

        var name = Quote(function.Name);
        var create =
            $"FUNCTION {name} ({ParameterList(function.Parameters)}) RETURNS {returns}" +
            $"{BodyStart}{open}{function.Definition.Trim()}{close}";

        // SQL Server cannot turn a scalar function into a table function in place, or back.
        if (!await TryRunAsync($"CREATE OR ALTER {create}", IncompatibleObjectType, cancellationToken))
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
        // SQL Server needs one statement to add and another to drop, so both run in one transaction.
        var name = Quote(command.Table);
        var statements = new List<string>();
        if (command.AddColumns.Count > 0)
        {
            var added = command.AddColumns.Select(column => $"{Quote(column.Name)} {TypeName(column.DataKind)} NULL");
            statements.Add($"ALTER TABLE {name} ADD {string.Join(", ", added)}");
        }

        if (command.DropColumns.Count > 0)
        {
            var dropped = command.DropColumns.Distinct().Select(Quote);
            statements.Add($"ALTER TABLE {name} DROP COLUMN {string.Join(", ", dropped)}");
        }

        await RunInTransactionAsync(statements, cancellationToken);
    }

    // Queries

    private async Task<bool> SchemaExistsAsync(string schema, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            "SELECT 1 FROM sys.schemas WHERE name = @schema",
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", schema));
        return rows.Count > 0;
    }

    /// <summary>The SQL for a list of object type codes. The codes are constants in this class, never input.</summary>
    private static string InTypes(string[] types) => string.Join(", ", types.Select(type => $"'{type}'"));

    private async Task<bool> ObjectExistsAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        var rows = await ReadAsync(
            $"""
            SELECT 1
            FROM sys.objects o
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type IN ({InTypes(types)})
            """,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
        return rows.Count > 0;
    }

    private async Task<SqlTable?> GetTableAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        if (!await ObjectExistsAsync(name, TableTypes, cancellationToken))
        {
            return null;
        }

        return new SqlTable
        {
            Name = name,
            Columns = await GetColumnsAsync(name, TableTypes, cancellationToken),
            KeyColumns = await GetKeyColumnsAsync(name, cancellationToken),
            Indexes = await GetIndexesAsync(name, cancellationToken),
            ForeignKeys = await GetForeignKeysAsync(name, cancellationToken),
        };
    }

    private async Task<SqlView?> GetViewAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var definition = await GetDefinitionAsync(name, ViewTypes, cancellationToken);
        if (definition is null)
        {
            return null;
        }

        return new SqlView
        {
            Name = name,
            Definition = Body(definition, "", ""),
            Columns = await GetColumnsAsync(name, ViewTypes, cancellationToken),
        };
    }

    /// <summary>The primary key columns of a table in key order. Empty for a view or a table with no key.</summary>
    private Task<List<SqlColumnName>> GetKeyColumnsAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT c.name
            FROM sys.indexes i
            JOIN sys.objects o ON o.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE i.is_primary_key = 1 AND s.name = @schema AND o.name = @name
            ORDER BY ic.key_ordinal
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
        // anything at all on update, are disabled, or were added without checking the rows
        // already there. Delete action 0 is NO ACTION and 1 is CASCADE.
        var columns = await ReadAsync(
            """
            SELECT fk.name, rs.name, ro.name, c.name, rc.name,
                   CAST(CASE WHEN fk.delete_referential_action = 1 THEN 1 ELSE 0 END AS bit)
            FROM sys.foreign_keys fk
            JOIN sys.objects o ON o.object_id = fk.parent_object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.objects ro ON ro.object_id = fk.referenced_object_id
            JOIN sys.schemas rs ON rs.schema_id = ro.schema_id
            JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
            JOIN sys.columns c ON c.object_id = fkc.parent_object_id AND c.column_id = fkc.parent_column_id
            JOIN sys.columns rc ON rc.object_id = fkc.referenced_object_id AND rc.column_id = fkc.referenced_column_id
            WHERE s.name = @schema AND o.name = @name
              AND fk.delete_referential_action IN (0, 1) AND fk.update_referential_action = 0
              AND fk.is_disabled = 0 AND fk.is_not_trusted = 0
            ORDER BY fk.object_id, fkc.constraint_column_id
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
        string Index, bool IsUnique, string Column, bool IsDescending, bool IsIncluded);

    /// <summary>
    /// The secondary indexes of a table in name order, leaving out the ones <see cref="SqlIndex"/>
    /// cannot describe.
    /// </summary>
    private async Task<List<SqlIndex>> GetIndexesAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        // Index type 2 is a nonclustered rowstore index. Left out: the key's index, indexes that
        // back a unique constraint, filtered indexes, and clustered, columnstore, and other kinds.
        var columns = await ReadAsync(
            """
            SELECT i.name, i.is_unique, c.name, ic.is_descending_key, ic.is_included_column
            FROM sys.indexes i
            JOIN sys.objects o ON o.object_id = i.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            JOIN sys.index_columns ic ON ic.object_id = i.object_id AND ic.index_id = i.index_id
            JOIN sys.columns c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            WHERE s.name = @schema AND o.name = @name AND o.type = 'U'
              AND i.type = 2 AND i.is_primary_key = 0 AND i.is_unique_constraint = 0
              AND i.has_filter = 0 AND i.is_hypothetical = 0
            ORDER BY i.index_id, ic.is_included_column, ic.key_ordinal, ic.index_column_id
            """,
            reader => new CatalogIndexColumn(
                reader.GetString(0), reader.GetBoolean(1), reader.GetString(2),
                reader.GetBoolean(3), reader.GetBoolean(4)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        return columns
            .GroupBy(column => column.Index)
            .Select(index => new SqlIndex
            {
                Name = index.Key,
                KeyColumns = index.Where(column => !column.IsIncluded)
                    .Select(column => new SqlSort(new SqlColumnName(column.Column), column.IsDescending))
                    .ToList(),
                IncludedColumns = index.Where(column => column.IsIncluded)
                    .Select(column => new SqlColumnName(column.Column))
                    .ToList(),
                IsUnique = index.First().IsUnique,
            })
            .OrderBy(index => index.Name, StringComparer.Ordinal)
            .ToList();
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
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        var columns = await GetCatalogColumnsAsync(name, types, cancellationToken);
        return columns.Select(column => ToColumn(name, column)).ToList();
    }

    private Task<List<CatalogColumn>> GetCatalogColumnsAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        // TYPE_NAME of the system type resolves alias types such as sysname to their base type.
        return ReadAsync(
            $"""
            SELECT c.name, TYPE_NAME(c.system_type_id), c.is_nullable
            FROM sys.columns c
            JOIN sys.objects o ON o.object_id = c.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type IN ({InTypes(types)})
            ORDER BY c.column_id
            """,
            reader => new CatalogColumn(reader.GetString(0), reader.GetString(1), reader.GetBoolean(2)),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    private Task<List<SqlObjectName>> GetViewDependenciesAsync(
        SqlObjectName view, CancellationToken cancellationToken)
    {
        return ReadAsync(
            """
            SELECT DISTINCT rs.name, ro.name
            FROM sys.sql_expression_dependencies d
            JOIN sys.objects v ON v.object_id = d.referencing_id
            JOIN sys.schemas vs ON vs.schema_id = v.schema_id
            JOIN sys.objects ro ON ro.object_id = d.referenced_id
            JOIN sys.schemas rs ON rs.schema_id = ro.schema_id
            WHERE vs.name = @schema AND v.name = @name AND v.type = 'V'
            ORDER BY rs.name, ro.name
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", view.Schema),
            ("name", view.Name));
    }

    private async Task<SqlProcedure?> GetProcedureAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var definition = await GetDefinitionAsync(name, ProcedureTypes, cancellationToken);
        if (definition is null)
        {
            return null;
        }

        return new SqlProcedure
        {
            Name = name,
            Parameters = await GetParametersAsync(name, cancellationToken),
            Definition = Body(definition, ProcedureOpen, ProcedureClose),
        };
    }

    private async Task<SqlFunction?> GetFunctionAsync(SqlObjectName name, CancellationToken cancellationToken)
    {
        var definition = await GetDefinitionAsync(name, FunctionTypes, cancellationToken);
        if (definition is null)
        {
            return null;
        }

        var parameters = await GetParametersAsync(name, cancellationToken);
        if (await ObjectExistsAsync(name, TableFunctionTypes, cancellationToken))
        {
            return new SqlFunction
            {
                Name = name,
                Parameters = parameters,
                ReturnColumns = await GetColumnsAsync(name, TableFunctionTypes, cancellationToken),
                Definition = Body(definition, TableFunctionOpen, TableFunctionClose),
            };
        }

        // A scalar function's return value is recorded as parameter 0.
        var returnTypes = await ReadAsync(
            RoutineParametersSql + " AND p.parameter_id = 0",
            reader => reader.GetString(1),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));

        return new SqlFunction
        {
            Name = name,
            Parameters = parameters,
            ReturnKind = DataKindOf(returnTypes.Single(), $"The return value of {name.Schema}.{name.Name}"),
            Definition = Body(definition, ScalarFunctionOpen, ScalarFunctionClose),
        };
    }

    private const string RoutineParametersSql =
        """
        SELECT p.name, TYPE_NAME(p.system_type_id), p.is_output, p.parameter_id
        FROM sys.parameters p
        JOIN sys.objects o ON o.object_id = p.object_id
        JOIN sys.schemas s ON s.schema_id = o.schema_id
        WHERE s.name = @schema AND o.name = @name
        """;

    private async Task<List<SqlRoutineParameter>> GetParametersAsync(
        SqlObjectName name, CancellationToken cancellationToken)
    {
        var owner = $"{name.Schema}.{name.Name}";
        return await ReadAsync(
            RoutineParametersSql + " AND p.parameter_id > 0 ORDER BY p.parameter_id",
            reader =>
            {
                var parameter = reader.GetString(0).TrimStart('@');
                if (reader.GetBoolean(2))
                {
                    throw new NotSupportedException(
                        $"Parameter {parameter} of {owner} is an OUTPUT parameter, which ABCDw does not support.");
                }

                return new SqlRoutineParameter
                {
                    Name = parameter,
                    DataKind = DataKindOf(reader.GetString(1), $"Parameter {parameter} of {owner}"),
                };
            },
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
    }

    /// <summary>The full CREATE statement SQL Server stored for a view or routine, or null when it does not exist.</summary>
    private async Task<string?> GetDefinitionAsync(
        SqlObjectName name, string[] types, CancellationToken cancellationToken)
    {
        var definitions = await ReadAsync(
            $"""
            SELECT m.definition
            FROM sys.sql_modules m
            JOIN sys.objects o ON o.object_id = m.object_id
            JOIN sys.schemas s ON s.schema_id = o.schema_id
            WHERE s.name = @schema AND o.name = @name AND o.type IN ({InTypes(types)})
            """,
            reader => reader.GetString(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name));
        return definitions.Count > 0 ? definitions[0] : null;
    }

    /// <summary>
    /// Recovers the body from a stored CREATE statement by removing the header and wrapper this
    /// engine adds. A definition created some other way is returned whole.
    /// </summary>
    private static string Body(string definition, string open, string close)
    {
        var start = definition.IndexOf(BodyStart, StringComparison.Ordinal);
        if (start < 0)
        {
            return definition;
        }

        var body = definition[(start + BodyStart.Length)..];
        return body.StartsWith(open, StringComparison.Ordinal)
            && body.EndsWith(close, StringComparison.Ordinal)
            && body.Length >= open.Length + close.Length
                ? body[open.Length..^close.Length]
                : definition;
    }

    // Database access

    private async Task RunAsync(string sql, CancellationToken cancellationToken)
    {
        if (_session.Value is { } session)
        {
            session.Statements.Add(sql);
            await using var batched = new SqlCommand(sql, session.Connection, session.Transaction);
            await batched.ExecuteNonQueryAsync(cancellationToken);
            return;
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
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

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        foreach (var sql in statements)
        {
            await using var command = new SqlCommand(sql, connection, transaction);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
    }

    private async Task<List<T>> ReadAsync<T>(
        string sql,
        Func<SqlDataReader, T> map,
        CancellationToken cancellationToken,
        params (string Name, object Value)[] parameters)
    {
        // Inside a batch, reads use the batch's transaction so they see its uncommitted changes.
        var session = _session.Value;
        await using var connection = session is null ? new SqlConnection(_connectionString) : null;
        if (connection is not null)
        {
            await connection.OpenAsync(cancellationToken);
        }

        await using var command = new SqlCommand(sql, session?.Connection ?? connection, session?.Transaction);
        foreach (var (name, value) in parameters)
        {
            command.Parameters.AddWithValue($"@{name}", value);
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
