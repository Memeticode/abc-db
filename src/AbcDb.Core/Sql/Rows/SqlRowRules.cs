using System.Globalization;

namespace AbcDb;

/// <summary>
/// The rules every database engine applies to filters and sorts in a <see cref="GetRowsQuery"/>,
/// so a query is accepted or rejected the same way whichever engine runs it.
/// </summary>
public static class SqlRowRules
{
    /// <summary>
    /// Checks that a filter fits its column and returns the value to compare with, converted to
    /// the .NET type listed on <see cref="SqlRowSet"/> for the column's data kind.
    /// </summary>
    /// <returns>
    /// The converted value, or null for <see cref="SqlFilterOperator.IsNull"/> and
    /// <see cref="SqlFilterOperator.IsNotNull"/>, which compare with nothing.
    /// </returns>
    /// <exception cref="ArgumentException">
    /// The operator cannot be used on the column, the value is missing, or the value has the wrong type.
    /// </exception>
    public static object? CheckFilter(SqlFilter filter, SqlColumn column)
    {
        var kind = column.DataKind;
        if (filter.Operator is SqlFilterOperator.IsNull or SqlFilterOperator.IsNotNull)
        {
            return null;
        }

        var supported = filter.Operator switch
        {
            SqlFilterOperator.Equal or SqlFilterOperator.NotEqual =>
                kind is not (SqlDataKind.JSON or SqlDataKind.Binary),
            SqlFilterOperator.LessThan or SqlFilterOperator.LessThanOrEqual
                or SqlFilterOperator.GreaterThan or SqlFilterOperator.GreaterThanOrEqual =>
                kind is not (SqlDataKind.JSON or SqlDataKind.Binary or SqlDataKind.Boolean or SqlDataKind.Uuid),
            SqlFilterOperator.Contains or SqlFilterOperator.StartsWith => kind is SqlDataKind.String,
            _ => throw new ArgumentException($"'{filter.Operator}' is not a known filter operator."),
        };

        if (!supported)
        {
            throw new ArgumentException(
                $"The filter operator {filter.Operator} cannot be used on column '{column.Name.Name}', " +
                $"which holds {kind} values.");
        }

        if (filter.Value is null)
        {
            throw new ArgumentException(
                $"The {filter.Operator} filter on column '{column.Name.Name}' needs a value. " +
                $"Use {nameof(SqlFilterOperator.IsNull)} or {nameof(SqlFilterOperator.IsNotNull)} to test for null.");
        }

        return ConvertValue(filter.Value, column);
    }

    /// <summary>Checks that rows can be sorted on the column.</summary>
    /// <exception cref="ArgumentException">The column holds JSON or binary values.</exception>
    public static void CheckSort(SqlColumn column)
    {
        if (column.DataKind is SqlDataKind.JSON or SqlDataKind.Binary)
        {
            throw new ArgumentException(
                $"Column '{column.Name.Name}' cannot be sorted because it holds {column.DataKind} values.");
        }
    }

    private static object ConvertValue(object value, SqlColumn column)
    {
        try
        {
            object? converted = column.DataKind switch
            {
                SqlDataKind.Boolean => value as bool?,
                SqlDataKind.Int16 when IsInteger(value) => Convert.ToInt16(value, CultureInfo.InvariantCulture),
                SqlDataKind.Int32 when IsInteger(value) => Convert.ToInt32(value, CultureInfo.InvariantCulture),
                SqlDataKind.Int64 when IsInteger(value) => Convert.ToInt64(value, CultureInfo.InvariantCulture),
                SqlDataKind.Float32 when IsNumber(value) => Convert.ToSingle(value, CultureInfo.InvariantCulture),
                SqlDataKind.Float64 when IsNumber(value) => Convert.ToDouble(value, CultureInfo.InvariantCulture),
                SqlDataKind.Decimal when IsNumber(value) => Convert.ToDecimal(value, CultureInfo.InvariantCulture),
                SqlDataKind.String => value as string,
                SqlDataKind.Uuid => value as Guid?,
                SqlDataKind.Date => value as DateOnly?,
                SqlDataKind.Time => value as TimeOnly?,
                // The column has no time zone, so the value is compared exactly as written.
                SqlDataKind.DateTime when value is DateTime dateTime =>
                    DateTime.SpecifyKind(dateTime, DateTimeKind.Unspecified),
                SqlDataKind.DateTimeOffset when value is DateTimeOffset instant => instant.ToUniversalTime(),
                _ => null,
            };

            if (converted is not null)
            {
                return converted;
            }
        }
        catch (Exception e) when (e is OverflowException or InvalidCastException)
        {
            throw new ArgumentException(
                $"The filter value {value} does not fit column '{column.Name.Name}', " +
                $"which holds {column.DataKind} values.",
                e);
        }

        throw new ArgumentException(
            $"A filter value of type {value.GetType().Name} cannot be compared to column " +
            $"'{column.Name.Name}', which holds {column.DataKind} values.");
    }

    private static bool IsInteger(object value) =>
        value is sbyte or byte or short or ushort or int or uint or long or ulong;

    private static bool IsNumber(object value) => IsInteger(value) || value is float or double or decimal;
}
