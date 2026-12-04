using System.Data;
using AbcDw.Engine.ContractTests;
using AbcDw.Engine.SqlServer.Tests;
using Microsoft.Data.SqlClient;
using Testcontainers.MsSql;
using Xunit;

// One SQL Server container serves every test class in this project.
[assembly: AssemblyFixture(typeof(SqlServerFixture))]

namespace AbcDw.Engine.SqlServer.Tests;

/// <summary>Runs the contract tests against SQL Server in a throwaway container.</summary>
public sealed class SqlServerFixture : SqlEngineFixture
{
    private readonly MsSqlContainer _container =
        new MsSqlBuilder("mcr.microsoft.com/mssql/server:2025-latest").Build();

    private SqlServerSqlDbController? _controller;

    public override ISqlDbController Controller =>
        _controller ?? throw new InvalidOperationException("The fixture has not been initialized.");

    public override async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _controller = new SqlServerSqlDbController(_container.GetConnectionString());
        await _controller.ExecuteAsync(new CreateSchemaCommand("transform"));
        await _controller.ExecuteAsync(new CreateSchemaCommand("warehouse"));
    }

    public override async ValueTask DisposeAsync() => await _container.DisposeAsync();

    public override string ParameterReference(string parameterName) => $"@{parameterName}";

    public override Task CreateTableWithUnsupportedColumnAsync(SqlObjectName table) => ExecuteAsync(
        $"""
        CREATE TABLE [{table.Schema}].[{table.Name}] (id bigint, outline xml);
        INSERT INTO [{table.Schema}].[{table.Name}] VALUES (7, '<point x="1" y="2" />');
        """);

    public override async Task InsertRowsAsync(
        SqlObjectName table, IReadOnlyList<string> columns, params object?[][] rows)
    {
        var definition = await Controller.QueryAsync(new GetTableQuery(table))
            ?? throw new InvalidOperationException($"Table {table.Schema}.{table.Name} does not exist.");
        var kinds = columns
            .Select(column => definition.Columns.Single(candidate => candidate.Name.Name == column).DataKind)
            .ToArray();

        var sql =
            $"INSERT INTO [{table.Schema}].[{table.Name}] " +
            $"({string.Join(", ", columns.Select(column => $"[{column}]"))}) " +
            $"VALUES ({string.Join(", ", columns.Select((_, index) => $"@p{index}"))})";

        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        foreach (var row in rows)
        {
            await using var command = new SqlCommand(sql, connection);
            for (var i = 0; i < columns.Count; i++)
            {
                command.Parameters.Add(new SqlParameter($"@p{i}", DbType(kinds[i]))
                {
                    Value = row[i] ?? DBNull.Value,
                });
            }

            await command.ExecuteNonQueryAsync();
        }
    }

    public override async Task SetColumnAsync(SqlObjectName table, string column, string value)
    {
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(
            $"UPDATE [{table.Schema}].[{table.Name}] SET [{column}] = @value", connection);
        command.Parameters.AddWithValue("@value", value);
        await command.ExecuteNonQueryAsync();
    }

    public override Task DeleteRowsAsync(SqlObjectName table) =>
        ExecuteAsync($"DELETE FROM [{table.Schema}].[{table.Name}]");

    /// <summary>Runs SQL directly, for setup that SQL Server-only tests need.</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new SqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new SqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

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
        SqlDataKind.Binary => SqlDbType.VarBinary,
        SqlDataKind.Date => SqlDbType.Date,
        SqlDataKind.Time => SqlDbType.Time,
        SqlDataKind.DateTime => SqlDbType.DateTime2,
        SqlDataKind.DateTimeOffset => SqlDbType.DateTimeOffset,
        // JSON text is sent as a string and converted by the json column.
        SqlDataKind.JSON => SqlDbType.NVarChar,
        _ => throw new NotSupportedException($"No SQL Server parameter type for data kind '{kind}'."),
    };
}
