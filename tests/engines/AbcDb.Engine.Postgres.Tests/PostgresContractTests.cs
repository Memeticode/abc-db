using AbcDb.Engine.ContractTests;

namespace AbcDb.Engine.Postgres.Tests;

// Each class runs one part of the shared ISqlDbController contract against PostgreSQL.
// The tests themselves live in AbcDb.Engine.ContractTests.

public sealed class PostgresSchemaTests(PostgresFixture postgres) : SchemaContractTests(postgres);

public sealed class PostgresTableTests(PostgresFixture postgres) : TableContractTests(postgres);

public sealed class PostgresViewTests(PostgresFixture postgres) : ViewContractTests(postgres);

public sealed class PostgresRoutineTests(PostgresFixture postgres) : RoutineContractTests(postgres);

public sealed class PostgresRowsTests(PostgresFixture postgres) : RowsContractTests(postgres);

public sealed class PostgresAlterTableTests(PostgresFixture postgres) : AlterTableContractTests(postgres);

public sealed class PostgresBatchTests(PostgresFixture postgres) : BatchContractTests(postgres);
