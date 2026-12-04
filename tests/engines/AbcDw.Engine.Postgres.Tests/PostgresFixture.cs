using AbcDw.Engine.ContractTests;
using AbcDw.Engine.Postgres.Tests;
using Npgsql;
using NpgsqlTypes;
using Testcontainers.PostgreSql;
using Xunit;

// One PostgreSQL container serves every test class in this project.
[assembly: AssemblyFixture(typeof(PostgresFixture))]

namespace AbcDw.Engine.Postgres.Tests;

/// <summary>Runs the contract tests against PostgreSQL in a throwaway container.</summary>
public sealed class PostgresFixture : SqlEngineFixture
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();
    private PostgresSqlDbController? _controller;

    public override ISqlDbController Controller =>
        _controller ?? throw new InvalidOperationException("The fixture has not been initialized.");

    public override async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        _controller = new PostgresSqlDbController(_container.GetConnectionString());
        await _controller.ExecuteAsync(new CreateSchemaCommand("transform"));
        await _controller.ExecuteAsync(new CreateSchemaCommand("warehouse"));
    }

    public override async ValueTask DisposeAsync()
    {
        if (_controller is not null)
        {
            await _controller.DisposeAsync();
        }

        await _container.DisposeAsync();
    }

    public override string ParameterReference(string parameterName) => parameterName;

    public override Task CreateTableWithUnsupportedColumnAsync(SqlObjectName table) => ExecuteAsync(
        $"""
        CREATE TABLE "{table.Schema}"."{table.Name}" (id bigint, outline point);
        INSERT INTO "{table.Schema}"."{table.Name}" VALUES (7, point(1, 2));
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
            $"INSERT INTO \"{table.Schema}\".\"{table.Name}\" " +
            $"({string.Join(", ", columns.Select(column => $"\"{column}\""))}) " +
            $"VALUES ({string.Join(", ", columns.Select((_, index) => $"@p{index}"))})";

        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        foreach (var row in rows)
        {
            await using var command = new NpgsqlCommand(sql, connection);
            for (var i = 0; i < columns.Count; i++)
            {
                command.Parameters.Add(new NpgsqlParameter($"p{i}", DbType(kinds[i]))
                {
                    // PostgreSQL stores an instant in UTC and Npgsql only accepts it that way.
                    Value = row[i] switch
                    {
                        null => DBNull.Value,
                        DateTimeOffset instant => instant.ToUniversalTime(),
                        var value => value,
                    },
                });
            }

            await command.ExecuteNonQueryAsync();
        }
    }

    public override async Task SetColumnAsync(SqlObjectName table, string column, string value)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(
            $"UPDATE \"{table.Schema}\".\"{table.Name}\" SET \"{column}\" = @value", connection);
        command.Parameters.AddWithValue("value", value);
        await command.ExecuteNonQueryAsync();
    }

    public override Task DeleteRowsAsync(SqlObjectName table) =>
        ExecuteAsync($"DELETE FROM \"{table.Schema}\".\"{table.Name}\"");

    /// <summary>Runs SQL directly, for setup that PostgreSQL-only tests need.</summary>
    public async Task ExecuteAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(_container.GetConnectionString());
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync();
    }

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
        SqlDataKind.Binary => NpgsqlDbType.Bytea,
        SqlDataKind.Date => NpgsqlDbType.Date,
        SqlDataKind.Time => NpgsqlDbType.Time,
        SqlDataKind.DateTime => NpgsqlDbType.Timestamp,
        SqlDataKind.DateTimeOffset => NpgsqlDbType.TimestampTz,
        SqlDataKind.JSON => NpgsqlDbType.Jsonb,
        _ => throw new NotSupportedException($"No PostgreSQL parameter type for data kind '{kind}'."),
    };
}
