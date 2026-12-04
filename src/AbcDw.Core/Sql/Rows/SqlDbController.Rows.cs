using System.Data.Common;

namespace AbcDw;

// Reading, adding, changing, and removing rows.
public abstract partial class SqlDbController
{
    // Reading

    /// <summary>What an engine needs to read one page of rows.</summary>
    /// <param name="Source">The table or view to read.</param>
    /// <param name="Columns">The columns to return, in order.</param>
    /// <param name="Where">The WHERE clause with a leading space, or nothing when every row matches.</param>
    /// <param name="Orderings">The ORDER BY terms, most significant first. Empty when no order was asked for and the source has no key.</param>
    /// <param name="Values">The values the WHERE clause refers to as parameters.</param>
    /// <param name="Limit">The most rows to return.</param>
    /// <param name="Offset">How many matching rows to skip first.</param>
    protected sealed record SqlRowsRead(
        SqlObjectName Source,
        IReadOnlyList<SqlColumn> Columns,
        string Where,
        IReadOnlyList<string> Orderings,
        IReadOnlyList<SqlParameterValue> Values,
        int Limit,
        int Offset);

    /// <summary>
    /// The columns of a table or view as the system catalog describes them, in order. Empty
    /// when it does not exist.
    /// </summary>
    protected abstract Task<List<SqlCatalogColumn>> GetReadableColumnsAsync(
        SqlObjectName source, CancellationToken cancellationToken);

    /// <summary>
    /// Reads one page of rows and the total number of matching rows, both from the same
    /// snapshot of the data. Each value is null or the .NET type listed on <see cref="SqlRowSet"/>.
    /// </summary>
    protected abstract Task<SqlRowSet> ReadRowsAsync(SqlRowsRead read, CancellationToken cancellationToken);

    /// <summary>One ORDER BY or index key term for a column. Null must sort as the smallest value.</summary>
    protected abstract string SortSql(SqlSort sort);

    /// <summary>
    /// The condition that a text column matches a pattern, ignoring case. The pattern arrives
    /// as a parameter and uses <c>%</c> for any text and <c>\</c> as its escape character.
    /// </summary>
    /// <param name="column">The quoted column name.</param>
    /// <param name="parameter">The parameter's name, without a prefix.</param>
    protected abstract string TextMatchSql(string column, string parameter);

    /// <summary>Escapes the characters that have a special meaning in the engine's patterns.</summary>
    protected abstract string EscapeLike(string text);

    /// <summary>
    /// The expression that compares a text column exactly, character for character. By default
    /// the column itself, for an engine that already compares text that way.
    /// </summary>
    /// <param name="column">The quoted column name.</param>
    protected virtual string ExactTextSql(string column) => column;

    private async Task<SqlRowSet> GetRowsAsync(GetRowsQuery query, CancellationToken cancellationToken)
    {
        var sourceLabel = Label(query.Source);
        var catalogColumns = await GetReadableColumnsAsync(query.Source, cancellationToken);
        if (catalogColumns.Count == 0)
        {
            throw new InvalidOperationException($"Cannot read rows because {sourceLabel} does not exist.");
        }

        // Only columns the query names have to map to a data kind, so a table with an
        // unsupported column can still be read by leaving that column out.
        var byName = catalogColumns.ToDictionary(column => column.Name, StringComparer.Ordinal);
        SqlColumn Resolve(SqlColumnName name) => byName.TryGetValue(name.Name ?? "", out var column)
            ? ToColumn(query.Source, column)
            : throw new ArgumentException($"{sourceLabel} has no column named '{name.Name}'.");

        var columns = query.Columns.Count > 0
            ? query.Columns.Select(Resolve).ToList()
            : catalogColumns.Select(column => ToColumn(query.Source, column)).ToList();

        var values = new List<SqlParameterValue>();
        var conditions = query.Filters.Select(filter => FilterSql(filter, Resolve(filter.Column), values)).ToList();
        var where = conditions.Count > 0 ? $" WHERE {string.Join(" AND ", conditions)}" : "";

        var orderings = new List<string>();
        var ordered = new HashSet<SqlColumnName>();
        foreach (var sort in query.Sorts)
        {
            SqlRowRules.CheckSort(Resolve(sort.Column));
            if (ordered.Add(sort.Column))
            {
                orderings.Add(SortSql(sort));
            }
        }

        // The key columns break ties, so paging through a table is stable.
        foreach (var key in await GetKeyColumnsAsync(query.Source, cancellationToken))
        {
            if (ordered.Add(key))
            {
                orderings.Add($"{Quote(key)} ASC");
            }
        }

        return await ReadRowsAsync(
            new SqlRowsRead(query.Source, columns, where, orderings, values, query.Limit, query.Offset),
            cancellationToken);
    }

    /// <summary>Builds the SQL for one filter and records its value as a parameter.</summary>
    private string FilterSql(SqlFilter filter, SqlColumn column, List<SqlParameterValue> values)
    {
        var name = Quote(column.Name);
        if (filter.Operator == SqlFilterOperator.IsNull)
        {
            return $"{name} IS NULL";
        }

        if (filter.Operator == SqlFilterOperator.IsNotNull)
        {
            return $"{name} IS NOT NULL";
        }

        var value = SqlRowRules.CheckFilter(filter, column)!;
        var parameter = $"p{values.Count}";

        switch (filter.Operator)
        {
            case SqlFilterOperator.Contains:
                values.Add(new SqlParameterValue(parameter, SqlDataKind.String, $"%{EscapeLike((string)value)}%"));
                return TextMatchSql(name, parameter);
            case SqlFilterOperator.StartsWith:
                values.Add(new SqlParameterValue(parameter, SqlDataKind.String, $"{EscapeLike((string)value)}%"));
                return TextMatchSql(name, parameter);
        }

        values.Add(new SqlParameterValue(parameter, column.DataKind, value));

        // Text equality is exact on every engine.
        var left = column.DataKind == SqlDataKind.String
            && filter.Operator is SqlFilterOperator.Equal or SqlFilterOperator.NotEqual
                ? ExactTextSql(name)
                : name;
        var comparison = filter.Operator switch
        {
            SqlFilterOperator.Equal => "=",
            // IS DISTINCT FROM also matches rows where the column is null.
            SqlFilterOperator.NotEqual => "IS DISTINCT FROM",
            SqlFilterOperator.LessThan => "<",
            SqlFilterOperator.LessThanOrEqual => "<=",
            SqlFilterOperator.GreaterThan => ">",
            _ => ">=",
        };
        return $"{left} {comparison} @{parameter}";
    }

    // Changing

    /// <summary>The most parameters the engine takes in one statement, with room to spare.</summary>
    protected abstract int MaxParametersPerStatement { get; }

    /// <summary>The most rows the engine takes in one list of values. By default there is no limit.</summary>
    protected virtual int MaxRowsPerStatement => int.MaxValue;

    /// <summary>
    /// The statement that adds rows to a table, or changes the rows whose key is already there.
    /// </summary>
    /// <param name="table">The table, with its columns and key.</param>
    /// <param name="columns">The columns that values are given for. They include every key column.</param>
    /// <param name="values">The rows as lists of parameters, in the form <c>(@p0, @p1), (@p2, @p3)</c>.</param>
    protected abstract string UpsertSql(SqlTable table, IReadOnlyList<SqlColumnName> columns, string values);

    /// <summary>
    /// Runs a statement that changes rows and returns how many rows it changed itself, not
    /// counting rows changed by the table's triggers.
    /// </summary>
    protected virtual async Task<long> ExecuteRowStatementAsync(DbCommand command, CancellationToken cancellationToken) =>
        await command.ExecuteNonQueryAsync(cancellationToken);

    /// <summary>One statement that changes rows, with the values it sends as parameters.</summary>
    private sealed record RowStatement(string Sql, List<SqlParameterValue> Values);

    private async Task InsertRowsAsync(InsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add rows", cancellationToken);
        var rows = SqlRowRules.CheckInsert(table, command.Columns, command.Rows);

        var insertInto = $"INSERT INTO {Quote(command.Table)} ({string.Join(", ", command.Columns.Select(Quote))})";
        var statements = ValuesLists(table, command.Columns, rows)
            .Select(values => new RowStatement($"{insertInto} VALUES {values.Sql}", values.Values))
            .ToList();
        await ChangeRowsAsync(statements, null, "add", command.Table, cancellationToken);
    }

    private async Task UpsertRowsAsync(UpsertRowsCommand command, CancellationToken cancellationToken)
    {
        var table = await GetRowTargetAsync(command.Table, "add or change rows", cancellationToken);
        var rows = SqlRowRules.CheckUpsert(table, command.Columns, command.Rows);

        var statements = ValuesLists(table, command.Columns, rows)
            .Select(values => new RowStatement(UpsertSql(table, command.Columns, values.Sql), values.Values))
            .ToList();
        await ChangeRowsAsync(statements, null, "add or change", command.Table, cancellationToken);
    }

    private async Task UpdateRowsAsync(UpdateRowsCommand command, CancellationToken cancellationToken)
    {
        SqlRowRules.CheckTarget(command.Filters, command.AllRows, command.ExpectedRowCount);
        var table = await GetRowTargetAsync(command.Table, "change rows", cancellationToken);
        var assignments = SqlRowRules.CheckUpdate(table, command.Values);

        var columns = table.Columns.ToDictionary(column => column.Name);
        var values = new List<SqlParameterValue>();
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

        var values = new List<SqlParameterValue>();
        var sql = $"DELETE FROM {Quote(command.Table)}{Where(table, command.Filters, values)}";
        await ChangeRowsAsync(
            [new RowStatement(sql, values)], command.ExpectedRowCount, "remove", command.Table, cancellationToken);
    }

    /// <summary>The table's columns and key, which is all that changing its rows needs to know.</summary>
    private async Task<SqlTable> GetRowTargetAsync(SqlObjectName name, string action, CancellationToken cancellationToken)
    {
        var columns = await GetTableColumnsAsync(name, cancellationToken);
        if (columns.Count == 0)
        {
            throw new InvalidOperationException($"Cannot {action} because table {Label(name)} does not exist.");
        }

        return new SqlTable
        {
            Name = name,
            Columns = columns,
            KeyColumns = await GetKeyColumnsAsync(name, cancellationToken),
        };
    }

    /// <summary>Records a value as a parameter and returns the parameter's name.</summary>
    private static string AddValue(List<SqlParameterValue> values, SqlColumn column, object? value)
    {
        var name = $"p{values.Count}";
        values.Add(new SqlParameterValue(name, column.DataKind, value ?? DBNull.Value));
        return name;
    }

    /// <summary>
    /// The value lists for the rows, as "(…), (…)", split over as many statements as the
    /// engine's parameter and row limits ask for.
    /// </summary>
    private IEnumerable<(string Sql, List<SqlParameterValue> Values)> ValuesLists(
        SqlTable table, IReadOnlyList<SqlColumnName> columnNames, IReadOnlyList<IReadOnlyList<object?>> rows)
    {
        var byName = table.Columns.ToDictionary(column => column.Name);
        var columns = columnNames.Select(name => byName[name]).ToList();
        var rowsPerStatement = Math.Clamp(MaxParametersPerStatement / columns.Count, 1, MaxRowsPerStatement);

        foreach (var chunk in rows.Chunk(rowsPerStatement))
        {
            var values = new List<SqlParameterValue>();
            var lists = chunk
                .Select(row => $"({string.Join(", ", row.Select((value, i) => $"@{AddValue(values, columns[i], value)}"))})")
                .ToList();
            yield return (string.Join(", ", lists), values);
        }
    }

    /// <summary>The WHERE clause for the filters, or nothing when there are none.</summary>
    private string Where(SqlTable table, IReadOnlyList<SqlFilter> filters, List<SqlParameterValue> values)
    {
        var columns = table.Columns.ToDictionary(column => column.Name);
        var conditions = filters
            .Select(filter => columns.TryGetValue(filter.Column, out var column)
                ? FilterSql(filter, column, values)
                : throw new ArgumentException($"{Label(table.Name)} has no column named '{filter.Column.Name}'."))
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
            CheckRowCount(await RunAllAsync(session.Connection, session.Transaction), expectedRowCount, verb, table);
            return;
        }

        await using var connection = await OpenChangeConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        CheckRowCount(await RunAllAsync(connection, transaction), expectedRowCount, verb, table);
        await transaction.CommitAsync(cancellationToken);

        async Task<long> RunAllAsync(DbConnection onConnection, DbTransaction inTransaction)
        {
            long affected = 0;
            foreach (var statement in statements)
            {
                await using var command = CreateCommand(onConnection, inTransaction, statement.Sql);
                AddParameters(command, statement.Values);
                affected += await ExecuteRowStatementAsync(command, cancellationToken);
            }

            return affected;
        }
    }

    private static void CheckRowCount(long affected, int? expected, string verb, SqlObjectName table)
    {
        if (expected is { } count && affected != count)
        {
            throw new InvalidOperationException(
                $"The command was meant to {verb} {count} row(s) of {Label(table)} " +
                $"but matched {affected}. Nothing was changed.");
        }
    }
}
