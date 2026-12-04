using Xunit;

namespace AbcDw.Engine.ContractTests;

/// <summary>The tables and helpers the foreign key contract tests share.</summary>
public abstract class ForeignKeyContractTestsBase(SqlEngineFixture engine) : SqlContractTests(engine)
{
    /// <summary>A customers table keyed on a text <c>code</c>, with a unique index on <c>email</c>.</summary>
    protected static SqlTable CustomersTable(SqlObjectName name) => new()
    {
        Name = name,
        Columns =
        [
            new SqlColumn { Name = new("code"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("region"), DataKind = SqlDataKind.Int32 },
            new SqlColumn { Name = new("email"), DataKind = SqlDataKind.String },
        ],
        KeyColumns = [new("code")],
        Indexes =
        [
            new SqlIndex { Name = Unique("ux_email"), KeyColumns = [new SqlSort(new("email"))], IsUnique = true },
        ],
    };

    /// <summary>An invoices table with the given foreign keys.</summary>
    protected static SqlTable InvoicesTable(SqlObjectName name, params SqlForeignKey[] foreignKeys) => new()
    {
        Name = name,
        Columns =
        [
            new SqlColumn { Name = new("invoice_id"), DataKind = SqlDataKind.Int64, IsNullable = false },
            new SqlColumn { Name = new("customer_code"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("order_id"), DataKind = SqlDataKind.Int64 },
            new SqlColumn { Name = new("contact_email"), DataKind = SqlDataKind.String },
            new SqlColumn { Name = new("quantity"), DataKind = SqlDataKind.Int32 },
            new SqlColumn { Name = new("details"), DataKind = SqlDataKind.JSON },
        ],
        KeyColumns = [new("invoice_id")],
        ForeignKeys = foreignKeys,
    };

    protected static SqlForeignKey ForeignKey(
        string name,
        SqlObjectName referencedTable,
        string column,
        string referencedColumn,
        SqlForeignKeyAction onDelete = SqlForeignKeyAction.NoAction) => new()
    {
        Name = name,
        Columns = [new(column)],
        ReferencedTable = referencedTable,
        ReferencedColumns = [new(referencedColumn)],
        OnDelete = onDelete,
    };

    protected async Task<SqlObjectName> CreateCustomersAsync()
    {
        var name = new SqlObjectName("warehouse", Unique("customers"));
        await Controller.ExecuteAsync(new CreateTableCommand(CustomersTable(name)));
        return name;
    }

    protected async Task<SqlObjectName> CreateOrdersAsync()
    {
        var name = new SqlObjectName("warehouse", Unique("orders"));
        await Controller.ExecuteAsync(new CreateTableCommand(OrdersTable(name)));
        return name;
    }

    protected static void AssertSameForeignKey(SqlForeignKey expected, SqlForeignKey actual)
    {
        Assert.Equal(expected.Name, actual.Name);
        Assert.Equal(expected.Columns, actual.Columns);
        Assert.Equal(expected.ReferencedTable, actual.ReferencedTable);
        Assert.Equal(expected.ReferencedColumns, actual.ReferencedColumns);
        Assert.Equal(expected.OnDelete, actual.OnDelete);
    }
}
