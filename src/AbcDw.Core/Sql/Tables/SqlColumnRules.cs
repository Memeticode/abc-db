namespace AbcDw;

/// <summary>
/// The rules every database engine applies to the columns of a table that the database fills
/// in itself, so a table is accepted or rejected the same way whichever engine creates it.
/// </summary>
public static class SqlColumnRules
{
    /// <summary>Checks the generated columns of a table that is about to be created.</summary>
    /// <exception cref="ArgumentException">
    /// A generated column does not hold whole numbers, or the table has more than one.
    /// </exception>
    public static void Check(SqlTable table)
    {
        var label = $"{table.Name.Schema}.{table.Name.Name}";
        var generated = table.Columns.Where(column => column.IsGenerated).ToList();

        foreach (var column in generated)
        {
            if (column.DataKind is not (SqlDataKind.Int16 or SqlDataKind.Int32 or SqlDataKind.Int64))
            {
                throw new ArgumentException(
                    $"Column '{column.Name.Name}' of {label} cannot be filled in by the database because it " +
                    $"holds {column.DataKind} values. Only a column of whole numbers can.");
            }
        }

        if (generated.Count > 1)
        {
            throw new ArgumentException(
                $"{label} has {generated.Count} columns that the database fills in: " +
                $"{string.Join(", ", generated.Select(column => column.Name.Name))}. A table can have one.");
        }
    }

    /// <summary>Checks the columns that are about to be added to an existing table.</summary>
    /// <exception cref="ArgumentException">One of the columns is generated.</exception>
    public static void CheckAdded(SqlObjectName table, IReadOnlyList<SqlColumn> columns)
    {
        var generated = columns.FirstOrDefault(column => column.IsGenerated);
        if (generated is not null)
        {
            throw new ArgumentException(
                $"Column '{generated.Name.Name}' cannot be added to {table.Schema}.{table.Name} because the " +
                "database would fill it in. Such a column can only be created with its table.");
        }
    }
}
