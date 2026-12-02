using System.Data;
using System.Globalization;
using Npgsql;
using NpgsqlTypes;
using static AbcDb.Engine.Postgres.PostgresSql;

namespace AbcDb.Engine.Postgres;

// Reading rows from tables and views.
public sealed partial class PostgresSqlDbController
{
    /// <summary>Tables, partitioned tables, views, materialized views, and foreign tables.</summary>
    private static readonly string[] ReadableKinds = ["r", "p", "v", "m", "f"];

    /// <summary>A filter value waiting to be attached to a command as a typed parameter.</summary>
    private sealed record FilterValue(string Name, NpgsqlDbType Type, object Value);

    private async Task<SqlRowSet> GetRowsAsync(GetRowsQuery query, CancellationToken cancellationToken)
    {
        var sourceLabel = $"{query.Source.Schema}.{query.Source.Name}";
        var catalogColumns = await GetCatalogColumnsAsync(query.Source, ReadableKinds, cancellationToken);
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

        var values = new List<FilterValue>();
        var conditions = query.Filters.Select(filter => Condition(filter, Resolve(filter.Column), values)).ToList();
        var where = conditions.Count > 0 ? $" WHERE {string.Join(" AND ", conditions)}" : "";

        var orderings = new List<string>();
        var ordered = new HashSet<SqlColumnName>();
        foreach (var sort in query.Sorts)
        {
            var column = Resolve(sort.Column);
            SqlRowRules.CheckSort(column);
            if (ordered.Add(sort.Column))
            {
                // Pin where nulls go, so every engine orders them the same way.
                orderings.Add($"{Quote(sort.Column)} {(sort.Descending ? "DESC NULLS LAST" : "ASC NULLS FIRST")}");
            }
        }

        foreach (var key in await GetKeyColumnsAsync(query.Source, cancellationToken))
        {
            if (ordered.Add(key))
            {
                orderings.Add($"{Quote(key)} ASC");
            }
        }

        var from = Quote(query.Source);
        var orderBy = orderings.Count > 0 ? $" ORDER BY {string.Join(", ", orderings)}" : "";
        var countSql = $"SELECT count(*) FROM {from}{where}";
        var rowsSql =
            $"SELECT {string.Join(", ", columns.Select(column => Quote(column.Name)))} FROM {from}{where}{orderBy} " +
            $"LIMIT {query.Limit.ToString(CultureInfo.InvariantCulture)} " +
            $"OFFSET {query.Offset.ToString(CultureInfo.InvariantCulture)}";

        // One snapshot for both statements, so the total always matches the page.
        await using var connection = await _dataSource.OpenConnectionAsync(cancellationToken);
        await using var transaction = await connection.BeginTransactionAsync(
            IsolationLevel.RepeatableRead, cancellationToken);

        long total;
        await using (var count = new NpgsqlCommand(countSql, connection, transaction))
        {
            AddParameters(count, values);
            total = (long)(await count.ExecuteScalarAsync(cancellationToken))!;
        }

        var rows = new List<IReadOnlyList<object?>>();
        await using (var select = new NpgsqlCommand(rowsSql, connection, transaction))
        {
            AddParameters(select, values);
            await using var reader = await select.ExecuteReaderAsync(cancellationToken);
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new object?[columns.Count];
                for (var i = 0; i < columns.Count; i++)
                {
                    row[i] = reader.IsDBNull(i) ? null : ReadValue(reader, i, columns[i].DataKind);
                }

                rows.Add(row);
            }
        }

        await transaction.CommitAsync(cancellationToken);
        return new SqlRowSet { Columns = columns, Rows = rows, TotalRowCount = total };
    }

    private static void AddParameters(NpgsqlCommand command, List<FilterValue> values)
    {
        foreach (var value in values)
        {
            command.Parameters.Add(new NpgsqlParameter(value.Name, value.Type) { Value = value.Value });
        }
    }

    /// <summary>Builds the SQL for one filter and records its value as a parameter.</summary>
    private static string Condition(SqlFilter filter, SqlColumn column, List<FilterValue> values)
    {
        var name = Quote(column.Name);
        var kind = column.DataKind;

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
                values.Add(new FilterValue(parameter, NpgsqlDbType.Text, $"%{EscapeLike((string)value)}%"));
                return $"{name} ILIKE @{parameter} ESCAPE '\\'";
            case SqlFilterOperator.StartsWith:
                values.Add(new FilterValue(parameter, NpgsqlDbType.Text, $"{EscapeLike((string)value)}%"));
                return $"{name} ILIKE @{parameter} ESCAPE '\\'";
        }

        values.Add(new FilterValue(parameter, DbType(kind), value));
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
        return $"{name} {comparison} @{parameter}";
    }

    /// <summary>Escapes the characters that have a special meaning in a LIKE pattern.</summary>
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private static NpgsqlDbType DbType(SqlDataKind kind) => kind switch
    {
        SqlDataKind.Boolean => NpgsqlDbType.Boolean,
        SqlDataKind.Int16 => NpgsqlDbType.Smallint,
        SqlDataKind.Int32 => NpgsqlDbType.Integer,
        SqlDataKind.Int64 => NpgsqlDbType.Bigint,
        SqlDataKind.Float32 => NpgsqlDbType.Real,
        SqlDataKind.Float64 => NpgsqlDbType.Double,
        SqlDataKind.Decimal => NpgsqlDbType.Numeric,
        SqlDataKind.String => NpgsqlDbType.Text,
        SqlDataKind.Uuid => NpgsqlDbType.Uuid,
        SqlDataKind.Date => NpgsqlDbType.Date,
        SqlDataKind.Time => NpgsqlDbType.Time,
        SqlDataKind.DateTime => NpgsqlDbType.Timestamp,
        SqlDataKind.DateTimeOffset => NpgsqlDbType.TimestampTz,
        _ => throw new NotSupportedException($"Columns holding {kind} values cannot be compared to a value."),
    };

    private static object ReadValue(NpgsqlDataReader reader, int ordinal, SqlDataKind kind) => kind switch
    {
        SqlDataKind.Boolean => reader.GetBoolean(ordinal),
        SqlDataKind.Int16 => reader.GetInt16(ordinal),
        SqlDataKind.Int32 => reader.GetInt32(ordinal),
        SqlDataKind.Int64 => reader.GetInt64(ordinal),
        SqlDataKind.Float32 => reader.GetFloat(ordinal),
        SqlDataKind.Float64 => reader.GetDouble(ordinal),
        SqlDataKind.Decimal => reader.GetDecimal(ordinal),
        SqlDataKind.String => reader.GetString(ordinal),
        SqlDataKind.Uuid => reader.GetGuid(ordinal),
        SqlDataKind.Binary => reader.GetFieldValue<byte[]>(ordinal),
        SqlDataKind.Date => reader.GetFieldValue<DateOnly>(ordinal),
        SqlDataKind.Time => reader.GetFieldValue<TimeOnly>(ordinal),
        SqlDataKind.DateTime => reader.GetDateTime(ordinal),
        SqlDataKind.DateTimeOffset => reader.GetFieldValue<DateTimeOffset>(ordinal),
        SqlDataKind.JSON => reader.GetString(ordinal),
        _ => throw new NotSupportedException($"The PostgreSQL engine cannot read {kind} values."),
    };
}
