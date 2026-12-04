using AbcDw.Engine.ContractTests;

namespace AbcDw.Engine.Postgres.Tests;

// Each class runs one part of the shared ISqlDbController contract against PostgreSQL.
// The tests themselves live in AbcDw.Engine.ContractTests.

public sealed class PostgresSchemaTests(PostgresFixture postgres) : SchemaContractTests(postgres);

public sealed class PostgresTableTests(PostgresFixture postgres) : TableContractTests(postgres);

public sealed class PostgresIndexTests(PostgresFixture postgres) : IndexContractTests(postgres);

public sealed class PostgresIndexCommandTests(PostgresFixture postgres) : IndexCommandContractTests(postgres);

public sealed class PostgresForeignKeyTests(PostgresFixture postgres) : ForeignKeyContractTests(postgres);

public sealed class PostgresForeignKeyCascadeTests(PostgresFixture postgres) : ForeignKeyCascadeContractTests(postgres);

public sealed class PostgresForeignKeyCommandTests(PostgresFixture postgres) : ForeignKeyCommandContractTests(postgres);

public sealed class PostgresTriggerTests(PostgresFixture postgres) : TriggerContractTests(postgres);

public sealed class PostgresViewTests(PostgresFixture postgres) : ViewContractTests(postgres);

public sealed class PostgresRoutineTests(PostgresFixture postgres) : RoutineContractTests(postgres);

public sealed class PostgresRowsTests(PostgresFixture postgres) : RowsContractTests(postgres);

public sealed class PostgresRowCommandTests(PostgresFixture postgres) : RowCommandContractTests(postgres);

public sealed class PostgresAlterTableTests(PostgresFixture postgres) : AlterTableContractTests(postgres);

public sealed class PostgresGeneratedColumnTests(PostgresFixture postgres) : GeneratedColumnContractTests(postgres);

public sealed class PostgresBatchTests(PostgresFixture postgres) : BatchContractTests(postgres);

public sealed class PostgresOpenBatchTests(PostgresFixture postgres) : OpenBatchContractTests(postgres);

public sealed class PostgresDialectTests(PostgresFixture postgres) : DialectContractTests(postgres);

public sealed class PostgresContextTests(PostgresFixture postgres) : ContextContractTests(postgres);

public sealed class PostgresReferenceDataTests(PostgresFixture postgres) : ReferenceDataContractTests(postgres);
