using AbcDb.Engine.ContractTests;

namespace AbcDb.Engine.SqlServer.Tests;

// Each class runs one part of the shared ISqlDbController contract against SQL Server.
// The tests themselves live in AbcDb.Engine.ContractTests.

public sealed class SqlServerSchemaTests(SqlServerFixture sqlServer) : SchemaContractTests(sqlServer);

public sealed class SqlServerTableTests(SqlServerFixture sqlServer) : TableContractTests(sqlServer);

public sealed class SqlServerViewTests(SqlServerFixture sqlServer) : ViewContractTests(sqlServer);

public sealed class SqlServerRoutineTests(SqlServerFixture sqlServer) : RoutineContractTests(sqlServer);

public sealed class SqlServerRowsTests(SqlServerFixture sqlServer) : RowsContractTests(sqlServer);

public sealed class SqlServerAlterTableTests(SqlServerFixture sqlServer) : AlterTableContractTests(sqlServer);

public sealed class SqlServerBatchTests(SqlServerFixture sqlServer) : BatchContractTests(sqlServer);
