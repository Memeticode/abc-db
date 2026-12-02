using System.Data;
using System.Globalization;
using Microsoft.Data.SqlClient;
using static AbcDb.Engine.SqlServer.SqlServerSql;

namespace AbcDb.Engine.SqlServer;

// Reading rows from tables and views.
public sealed partial class SqlServerSqlDbController
{
    /// <summary>Tables and views.</summary>
    private static readonly string[] ReadableTypes = ["U", "V"];

    /// <summary>Compares text exactly, so equality does not depend on the database's collation.</summary>
    private const string ExactCollation = "Latin1_General_100_BIN2";

    /// <summary>Compares text ignoring case, whatever the database's collation.</summary>
    private const string IgnoreCaseCollation = "Latin1_General_100_CI_AS";

    private const string RowNumber = "[abcdb_row_number]";

    /// <summary>A filter value waiting to be attached to a command as a typed parameter.</summary>
    private sealed record FilterValue(string Name, SqlDbType Type, object Value);

    private async Task<SqlRowSet> GetRowsAsync(GetRowsQuery query, CancellationToken cancellationToken)
    {
        var sourceLabel = $"{query.Source.Schema}.{query.Source.Name}";
        var catalogColumns = await GetCatalogColumnsAsync(query.Source, ReadableTypes, cancellationToken);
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

        // SQL Server already sorts null as the smallest value, which is what the contract asks for.
        var orderings = new List<string>();
        var ordered = new HashSet<SqlColumnName>();
        foreach (var sort in query.Sorts)
        {
            SqlRowRules.CheckSort(Resolve(sort.Column));
            if (ordered.Add(sort.Column))
            {
                orderings.Add($"{Quote(sort.Column)} {(sort.Descending ? "DESC" : "ASC")}");
            }
        }

        foreach (var key in await GetKeyColumnsAsync(query.Source, cancellationToken))
        {
            if (ordered.Add(key))
            {
                orderings.Add($"{Quote(key)} ASC");
            }
        }

        // One statement returns both the total and the page, so they are read together.
        // The outer join keeps the total when the page is empty.
        var orderBy = orderings.Count > 0 ? string.Join(", ", orderings) : "(SELECT NULL)";
        var selected = columns.Select(column => column.DataKind == SqlDataKind.JSON
            ? $"CAST(page.{Quote(column.Name)} AS nvarchar(max))"
            : $"page.{Quote(column.Name)}");
        var first = query.Offset.ToString(CultureInfo.InvariantCulture);
        var last = ((long)query.Offset + query.Limit).ToString(CultureInfo.InvariantCulture);
        var sql =
            $"""
            WITH filtered AS (
                SELECT * FROM {Quote(query.Source)}{where}
            ),
            numbered AS (
                SELECT *, ROW_NUMBER() OVER (ORDER BY {orderBy}) AS {RowNumber} FROM filtered
            )
            SELECT total.matching, page.{RowNumber}, {string.Join(", ", selected)}
            FROM (SELECT COUNT_BIG(*) AS matching FROM filtered) AS total
            LEFT JOIN numbered AS page ON page.{RowNumber} > {first} AND page.{RowNumber} <= {last}
            ORDER BY page.{RowNumber}
            """;

        await using var connection = new SqlConnection(_connectionString);
        await connection.OpenAsync(cancellationToken);
        await using var command = new SqlCommand(sql, connection);
        foreach (var value in values)
        {
            command.Parameters.Add(new SqlParameter($"@{value.Name}", value.Type) { Value = value.Value });
        }

        long total = 0;
        var rows = new List<IReadOnlyList<object?>>();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        while (await reader.ReadAsync(cancellationToken))
        {
            total = reader.GetInt64(0);
            if (reader.IsDBNull(1))
            {
                // The outer join produced the total with no page row beside it.
                continue;
            }

            var row = new object?[columns.Count];
            for (var i = 0; i < columns.Count; i++)
            {
                row[i] = reader.IsDBNull(i + 2) ? null : ReadValue(reader, i + 2, columns[i].DataKind);
            }

            rows.Add(row);
        }

        return new SqlRowSet { Columns = columns, Rows = rows, TotalRowCount = total };
    }

    /// <summary>Builds the SQL for one filter and records its value as a parameter.</summary>
    private static string Condition(SqlFilter filter, SqlColumn column, List<FilterValue> values)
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
                values.Add(new FilterValue(parameter, SqlDbType.NVarChar, $"%{EscapeLike((string)value)}%"));
                return $"{name} COLLATE {IgnoreCaseCollation} LIKE @{parameter} ESCAPE '\\'";
            case SqlFilterOperator.StartsWith:
                values.Add(new FilterValue(parameter, SqlDbType.NVarChar, $"{EscapeLike((string)value)}%"));
                return $"{name} COLLATE {IgnoreCaseCollation} LIKE @{parameter} ESCAPE '\\'";
        }

        values.Add(new FilterValue(parameter, DbType(column.DataKind), value));

        // Text equality is exact on every engine, so it must not follow the database's collation.
        var left = column.DataKind == SqlDataKind.String
            && filter.Operator is SqlFilterOperator.Equal or SqlFilterOperator.NotEqual
                ? $"{name} COLLATE {ExactCollation}"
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

    /// <summary>Escapes the characters that have a special meaning in a LIKE pattern.</summary>
    private static string EscapeLike(string text) =>
        text.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_").Replace("[", "\\[");

    private static SqlDbType DbType(SqlDataKind kind) => kind switch
    {
        SqlDataKind.Boolean => SqlDbType.Bit,
        SqlDataKind.Int16 => SqlDbType.SmallInt,
        SqlDataKind.Int32 => SqlDbType.Int,
        SqlDataKind.Int64 => SqlDbType.BigInt,
        SqlDataKind.Float32 => SqlDbType.Real,
        SqlDataKind.Float64 => SqlDbType.Float,
        SqlDataKind.Decimal => SqlDbType.Decimal,
        SqlDataKind.String => SqlDbType.NVarChar,
        SqlDataKind.Uuid => SqlDbType.UniqueIdentifier,
        SqlDataKind.Date => SqlDbType.Date,
        SqlDataKind.Time => SqlDbType.Time,
        SqlDataKind.DateTime => SqlDbType.DateTime2,
        SqlDataKind.DateTimeOffset => SqlDbType.DateTimeOffset,
        _ => throw new NotSupportedException($"Columns holding {kind} values cannot be compared to a value."),
    };

    private static object ReadValue(SqlDataReader reader, int ordinal, SqlDataKind kind) => kind switch
    {
        SqlDataKind.Boolean => reader.GetBoolean(ordinal),
        // Convert covers the narrower types that map to the same kind, such as tinyint and money.
        SqlDataKind.Int16 => Convert.ToInt16(reader.GetValue(ordinal), CultureInfo.InvariantCulture),
        SqlDataKind.Int32 => reader.GetInt32(ordinal),
        SqlDataKind.Int64 => reader.GetInt64(ordinal),
        SqlDataKind.Float32 => reader.GetFloat(ordinal),
        SqlDataKind.Float64 => reader.GetDouble(ordinal),
        SqlDataKind.Decimal => Convert.ToDecimal(reader.GetValue(ordinal), CultureInfo.InvariantCulture),
        SqlDataKind.String => reader.GetString(ordinal),
        SqlDataKind.Uuid => reader.GetGuid(ordinal),
        SqlDataKind.Binary => reader.GetFieldValue<byte[]>(ordinal),
        SqlDataKind.Date => reader.GetFieldValue<DateOnly>(ordinal),
        SqlDataKind.Time => reader.GetFieldValue<TimeOnly>(ordinal),
        SqlDataKind.DateTime => DateTime.SpecifyKind(reader.GetDateTime(ordinal), DateTimeKind.Unspecified),
        SqlDataKind.DateTimeOffset => reader.GetDateTimeOffset(ordinal).ToUniversalTime(),
        SqlDataKind.JSON => reader.GetString(ordinal),
        _ => throw new NotSupportedException($"The SQL Server engine cannot read {kind} values."),
    };
}
