using Npgsql;
using NpgsqlTypes;
using static AbcDw.Engine.Postgres.PostgresSql;

namespace AbcDw.Engine.Postgres;

// Adding, changing, and removing rows.
public sealed partial class PostgresSqlDbController
{
    /// <summary>PostgreSQL takes at most 65,535 parameters in one statement; this leaves room to spare.</summary>
    private const int MaxParametersPerStatement = 60000;

    /// <summary>One statement that changes rows, with the values it sends as parameters.</summary>
    private sealed record RowStatement(string Sql, List<FilterValue> Values);

    private async Task InsertRowsAsync(InsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add rows", cancellationToken);
        var rows = SqlRowRules.CheckInsert(table, command.Columns, command.Rows);

        var statements = ValuesStatements(table, command.Columns, rows)
            .Select(values => new RowStatement($"{InsertInto(command)} VALUES {values.Sql}", values.Values))
            .ToList();
        await ChangeRowsAsync(statements, null, "add", command.Table, cancellationToken);

        static string InsertInto(InsertRowsCommand command) =>
            $"INSERT INTO {Quote(command.Table)} ({string.Join(", ", command.Columns.Select(Quote))})";
    }

    private async Task UpsertRowsAsync(UpsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add or change rows", cancellationToken);
        var rows = SqlRowRules.CheckUpsert(table, command.Columns, command.Rows);

        // EXCLUDED is the row that could not be added because its key is already there.
        var assignments = command.Columns
            .Where(column => !table.KeyColumns.Contains(column))
            .Select(column => $"{Quote(column)} = EXCLUDED.{Quote(column)}")
            .ToList();
        var onConflict =
            $"ON CONFLICT ({string.Join(", ", table.KeyColumns.Select(Quote))}) " +
            (assignments.Count > 0 ? $"DO UPDATE SET {string.Join(", ", assignments)}" : "DO NOTHING");
        var insertInto = $"INSERT INTO {Quote(command.Table)} ({string.Join(", ", command.Columns.Select(Quote))})";

        var statements = ValuesStatements(table, command.Columns, rows)
            .Select(values => new RowStatement($"{insertInto} VALUES {values.Sql} {onConflict}", values.Values))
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
        var columns = await GetColumnsAsync(name, TableKinds, cancellationToken);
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
            SqlDataKind.Binary => NpgsqlDbType.Bytea,
            SqlDataKind.JSON => NpgsqlDbType.Jsonb,
            var kind => DbType(kind),
        };
        var name = $"p{values.Count}";
        values.Add(new FilterValue(name, type, value ?? DBNull.Value));
        return name;
    }

    /// <summary>
    /// The value lists for the rows, as "(…), (…)", split over as many statements as the
    /// parameter limit asks for.
    /// </summary>
    private static IEnumerable<(string Sql, List<FilterValue> Values)> ValuesStatements(
        SqlTable table, IReadOnlyList<SqlColumnName> columnNames, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var byName = table.Columns.ToDictionary(column => column.Name);
        var columns = columnNames.Select(name => byName[name]).ToList();
        var rowsPerStatement = Math.Max(1, MaxParametersPerStatement / columns.Count);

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

        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        CheckRowCount(await RunAsync(statements, connection, transaction), expectedRowCount, verb, table);
        await transaction.CommitAsync(cancellationToken);

        async Task<long> RunAsync(
            IReadOnlyList<RowStatement> toRun, NpgsqlConnection connection, NpgsqlTransaction transaction)
        {
            long affected = 0;
            foreach (var statement in toRun)
            {
                await using var command = new NpgsqlCommand(statement.Sql, connection, transaction);
                AddParameters(command, statement.Values);
                affected += await command.ExecuteNonQueryAsync(cancellationToken);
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
