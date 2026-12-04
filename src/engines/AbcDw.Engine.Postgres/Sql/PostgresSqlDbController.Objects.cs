
namespace AbcDw.Engine.Postgres;

// Dropping objects and checking that they exist.
public sealed partial class PostgresSqlDbController
{
    private static readonly string[] TableKinds = ["r", "p"];
    private static readonly string[] ViewKinds = ["v"];

    protected override async Task DropObjectAsync(
        SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken)
    {
        var quoted = Quote(name);
        switch (kind)
        {
            case SqlObjectKind.Trigger:
                // Dropping the trigger function takes its triggers with it.
                if (await RoutineExistsAsync(name, isTriggerFunction: true, cancellationToken))
                {
                    await RunAsync($"DROP FUNCTION {quoted}() CASCADE", cancellationToken);
                }

                break;

            case SqlObjectKind.Table:
                // PostgreSQL drops a table's triggers with it but leaves their functions behind.
                var functions = await GetTriggerFunctionsAsync(name, cancellationToken);
                var statements = functions
                    .Select(function => $"DROP FUNCTION IF EXISTS {Quote(function)}()")
                    .Prepend($"DROP TABLE IF EXISTS {quoted}")
                    .ToList();
                await RunInTransactionAsync(statements, cancellationToken);
                break;

            default:
                await RunAsync($"DROP {KindKeyword(kind)} IF EXISTS {quoted}", cancellationToken);
                break;
        }
    }

    protected override Task<List<SqlObjectName>> GetTableNamesAsync(string schema, CancellationToken cancellationToken) =>
        ReadAsync(
            """
            SELECT n.nspname::text, c.relname::text
            FROM pg_class c
            JOIN pg_namespace n ON n.oid = c.relnamespace
            WHERE n.nspname = @schema AND c.relkind::text = ANY (@kinds)
            """,
            reader => new SqlObjectName(reader.GetString(0), reader.GetString(1)),
            cancellationToken,
            ("schema", schema),
            ("kinds", TableKinds));

    protected override async Task<bool> ObjectExistsAsync(
        SqlObjectName name, SqlObjectKind kind, CancellationToken cancellationToken)
    {
        if (kind is SqlObjectKind.Trigger)
        {
            return await TriggerExistsAsync(name, cancellationToken);
        }

        var (sql, kinds) = kind switch
        {
            SqlObjectKind.Table => (RelationExistsSql, TableKinds),
            SqlObjectKind.View => (RelationExistsSql, ViewKinds),
            SqlObjectKind.Procedure => (RoutineExistsSql, new[] { "p" }),
            SqlObjectKind.Function => (RoutineExistsSql, new[] { "f" }),
            _ => throw new NotSupportedException($"The PostgreSQL engine does not support object kind '{kind}'."),
        };

        var rows = await ReadAsync(
            sql,
            reader => reader.GetInt32(0),
            cancellationToken,
            ("schema", name.Schema),
            ("name", name.Name),
            ("kinds", kinds));
        return rows.Count > 0;
    }

    private const string RelationExistsSql =
        """
        SELECT 1
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        WHERE n.nspname = @schema AND c.relname = @name AND c.relkind::text = ANY (@kinds)
        """;

    private const string RoutineExistsSql =
        """
        SELECT 1
        FROM pg_proc p
        JOIN pg_namespace n ON n.oid = p.pronamespace
        WHERE n.nspname = @schema AND p.proname = @name AND p.prokind::text = ANY (@kinds)
          AND p.prorettype <> 'trigger'::regtype
        """;
}
