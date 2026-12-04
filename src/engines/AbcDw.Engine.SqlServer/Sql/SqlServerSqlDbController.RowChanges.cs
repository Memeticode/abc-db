using System.Data;
using Microsoft.Data.SqlClient;
using static AbcDw.Engine.SqlServer.SqlServerSql;

namespace AbcDw.Engine.SqlServer;

// Adding, changing, and removing rows.
public sealed partial class SqlServerSqlDbController
{
    /// <summary>SQL Server takes at most 2,100 parameters in one statement; this leaves room to spare.</summary>
    private const int MaxParametersPerStatement = 2000;

    /// <summary>SQL Server takes at most 1,000 rows in the VALUES list of an INSERT.</summary>
    private const int MaxRowsPerStatement = 1000;

    /// <summary>One statement that changes rows, with the values it sends as parameters.</summary>
    private sealed record RowStatement(string Sql, List<FilterValue> Values);

    private async Task InsertRowsAsync(InsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add rows", cancellationToken);
        var rows = SqlRowRules.CheckInsert(table, command.Columns, command.Rows);

        var insertInto = $"INSERT INTO {Quote(command.Table)} ({string.Join(", ", command.Columns.Select(Quote))})";
        var statements = ValuesStatements(table, command.Columns, rows)
            .Select(values => new RowStatement($"{insertInto} VALUES {values.Sql}", values.Values))
            .ToList();
        await ChangeRowsAsync(statements, null, "add", command.Table, cancellationToken);
    }

    private async Task UpsertRowsAsync(UpsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add or change rows", cancellationToken);
        var rows = SqlRowRules.CheckUpsert(table, command.Columns, command.Rows);

        var columns = string.Join(", ", command.Columns.Select(Quote));
        var match = string.Join(
            " AND ", table.KeyColumns.Select(key => $"target.{Quote(key)} = source.{Quote(key)}"));
        var assignments = command.Columns
            .Where(column => !table.KeyColumns.Contains(column))
            .Select(column => $"target.{Quote(column)} = source.{Quote(column)}")
            .ToList();
        var whenMatched = assignments.Count > 0
            ? $"WHEN MATCHED THEN UPDATE SET {string.Join(", ", assignments)} "
            : "";
        var inserted = string.Join(", ", command.Columns.Select(column => $"source.{Quote(column)}"));

        // HOLDLOCK keeps another session from adding the same key between the match and the insert.
        var statements = ValuesStatements(table, command.Columns, rows)
            .Select(values => new RowStatement(
                $"MERGE INTO {Quote(command.Table)} WITH (HOLDLOCK) AS target " +
                $"USING (VALUES {values.Sql}) AS source ({columns}) ON {match} " +
                $"{whenMatched}WHEN NOT MATCHED THEN INSERT ({columns}) VALUES ({inserted})",
                values.Values))
            .ToList();
        await ChangeRowsAsync(statements, null, "add or change", command.Table, cancellationToken);
    }

    private async Task UpdateRowsAsync(UpdateRowsCommand command, CancellationToken cancellationToken)
    {
        SqlRowRules.CheckTarget(command.Filters, command.AllRows, command.ExpectedRowCount);
        var table = await GetRowTargetAsync(command.Table, "change rows", cancellationToken);
        var assignments = SqlRowRules.CheckUpdate(table, command.Values);

        var columns = table.Columns.ToDictionary(column => column.Name);
        var values = new List<FilterValue>();
        var sets = new List<string>();
        foreach (var assignment in assignments)
        {
            sets.Add($"{Quote(assignment.Column)} = @{AddValue(values, columns[assignment.Column], assignment.Value)}");
        }

        var sql = $"UPDATE {Quote(command.Table)} SET {string.Join(", ", sets)}{Where(table, command.Filters, values)}";
        await ChangeRowsAsync(
            [new RowStatement(sql, values)], command.ExpectedRowCount, "change", command.Table, cancellationToken);
    }

    private async Task DeleteRowsAsync(DeleteRowsCommand command, CancellationToken cancellationToken)
    {
        SqlRowRules.CheckTarget(command.Filters, command.AllRows, command.ExpectedRowCount);
        var table = await GetRowTargetAsync(command.Table, "remove rows", cancellationToken);

        var values = new List<FilterValue>();
        var sql = $"DELETE FROM {Quote(command.Table)}{Where(table, command.Filters, values)}";
        await ChangeRowsAsync(
            [new RowStatement(sql, values)], command.ExpectedRowCount, "remove", command.Table, cancellationToken);
    }

    /// <summary>The table's columns and key, which is all that changing its rows needs to know.</summary>
    private async Task<SqlTable> GetRowTargetAsync(SqlObjectName name, string action, CancellationToken cancellationToken)
    {
        var columns = await GetColumnsAsync(name, TableTypes, cancellationToken);
        if (columns.Count == 0)
        {
            throw new InvalidOperationException(
                $"Cannot {action} because table {name.Schema}.{name.Name} does not exist.");
        }

        return new SqlTable
        {
            Name = name,
            Columns = columns,
            KeyColumns = await GetKeyColumnsAsync(name, cancellationToken),
        };
    }

    /// <summary>Records a value as a parameter and returns the parameter's name.</summary>
    private static string AddValue(List<FilterValue> values, SqlColumn column, object? value)
    {
        var type = column.DataKind switch
        {
            SqlDataKind.Binary => SqlDbType.VarBinary,
            // JSON text is sent as a string and converted by the json column.
            SqlDataKind.JSON => SqlDbType.NVarChar,
            var kind => DbType(kind),
        };
        var name = $"p{values.Count}";
        values.Add(new FilterValue(name, type, value ?? DBNull.Value));
        return name;
    }

    /// <summary>
    /// The value lists for the rows, as "(…), (…)", split over as many statements as the
    /// parameter and row limits ask for.
    /// </summary>
    private static IEnumerable<(string Sql, List<FilterValue> Values)> ValuesStatements(
        SqlTable table, IReadOnlyList<SqlColumnName> columnNames, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var byName = table.Columns.ToDictionary(column => column.Name);
        var columns = columnNames.Select(name => byName[name]).ToList();
        var rowsPerStatement = Math.Clamp(MaxParametersPerStatement / columns.Count, 1, MaxRowsPerStatement);

        foreach (var chunk in rows.Chunk(rowsPerStatement))
        {
            var values = new List<FilterValue>();
            var lists = chunk.Select(row =>
                $"({string.Join(", ", row.Select((value, i) => $"@{AddValue(values, columns[i], value)}"))})");
            yield return (string.Join(", ", lists.ToList()), values);
        }
    }

    /// <summary>The WHERE clause for the filters, or nothing when there are none.</summary>
    private static string Where(SqlTable table, IReadOnlyList<SqlFilter> filters, List<FilterValue> values)
    {
        var columns = table.Columns.ToDictionary(column => column.Name);
        var conditions = filters
            .Select(filter => columns.TryGetValue(filter.Column, out var column)
                ? Condition(filter, column, values)
                : throw new ArgumentException(
                    $"{table.Name.Schema}.{table.Name.Name} has no column named '{filter.Column.Name}'."))
            .ToList();
        return conditions.Count > 0 ? $" WHERE {string.Join(" AND ", conditions)}" : "";
    }

    /// <summary>
    /// Runs the statements as one unit, and undoes them when they did not touch the expected
    /// number of rows.
    /// </summary>
    private async Task ChangeRowsAsync(
        IReadOnlyList<RowStatement> statements,
        int? expectedRowCount,
        string verb,
        SqlObjectName table,
        CancellationToken cancellationToken)
    {
        if (_session.Value is { } session)
        {
            // Inside a batch, failing here fails the batch, which undoes everything.
            session.Statements.AddRange(statements.Select(statement => statement.Sql));
            CheckRowCount(
                await RunAsync(statements, session.Connection, session.Transaction), expectedRowCount, verb, table);
            return;
        }

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(cancellationToken);
        CheckRowCount(await RunAsync(statements, connection, transaction), expectedRowCount, verb, table);
        await transaction.CommitAsync(cancellationToken);

        async Task<long> RunAsync(IReadOnlyList<RowStatement> toRun, SqlConnection connection, SqlTransaction transaction)
        {
            long affected = 0;
            foreach (var statement in toRun)
            {
                // The count the client reports also includes rows changed by the table's
                // triggers. @@ROWCOUNT, read straight after the statement, counts its own rows only.
                await using var command = new SqlCommand(
                    $"SET NOCOUNT ON;\n{statement.Sql};\nSELECT @@ROWCOUNT;", connection, transaction);
                foreach (var value in statement.Values)
                {
                    command.Parameters.Add(new SqlParameter($"@{value.Name}", value.Type) { Value = value.Value });
                }

                affected += Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken));
            }

            return affected;
        }
    }

    private static void CheckRowCount(long affected, int? expected, string verb, SqlObjectName table)
    {
        if (expected is { } count && affected != count)
        {
            throw new InvalidOperationException(
                $"The command was meant to {verb} {count} row(s) of {table.Schema}.{table.Name} " +
                $"but matched {affected}. Nothing was changed.");
        }
    }
}
