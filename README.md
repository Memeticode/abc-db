# ABCDw

ABCDw is an all-in-one, self-hosted data warehouse (the "Dw" in the name). It models a business ontology, maps it to data through a semantic layer, and operates the SQL warehouse that supplies that data. An analyst can start with a concept such as **Sales Order**, read its definition, find the table and key that represent an order, and see when the data was last refreshed.

## Architecture

Each deployment uses two databases on one selected engine, either SQL Server 2025 or later, or PostgreSQL. SQL Server needs 2025 for its native `json` column type. A single ASP.NET Core host serves the web UI and API, resolves catalog mappings, and runs warehouse refreshes.

In `src/AbcDw.Core`, `Repositories/` holds contracts for retrieving and saving definitions. `Operations/` holds application queries and commands. Both a preview query and a load command can use the same repository to find a transformation by ID.

```mermaid
flowchart TD
    Clients["Web UI and CLI"] -->|request Sales Order members| Host["ABCDw host"]
    subgraph Catalog["AbcDwCatalog"]
        Ontology["ontology schema"]
        Mapping["mapping schema"]
        Mapping -->|references| Ontology
    end
    Host -->|1. Find Sales Order| Ontology
    Host -->|2. Look up its mapping| Mapping
    Mapping -->|transformation ID and member key| Host
    subgraph WarehouseDb["AbcDwData"]
        Transform["transform schema"]
        Warehouse["warehouse schema"]
        Transform -->|materializes into| Warehouse
    end
    Host -->|inspects input views| Transform
    Host -->|3. Query the mapped output table| Warehouse
```

| Database | Responsibility |
| --- | --- |
| `AbcDwCatalog` | The `ontology` schema defines populations, relations, and rules. Population subset relationships form a directed acyclic graph (DAG). The `mapping` schema connects these definitions to warehouse data through transformation IDs, member keys, relation endpoint keys, and rule validation views. |
| `AbcDwData` | Stores transformation definitions, authored SQL views, generated output tables and maintenance procedures, validation checks, and refresh history. |

For example, when a consumer asks for **Sales Order** members, the host looks up the population in `ontology` and reads its binding from `mapping`. The binding identifies the `sales_orders` transformation and its `order_id` member key. The host resolves the transformation to its published output table, queries that table on the warehouse connection, and returns the order IDs to the consumer.

## Transformations and refresh

Engineers author input views in native SQL. All six SQL object names derive from a stable transformation ID. The optional name supplies its display label. For ID `sales_orders`, the load procedure `transform.up_load_sales_orders` materializes `transform.v_input_sales_orders` into `warehouse.sales_orders`. The procedures `transform.up_create_sales_orders` and `transform.up_delete_sales_orders` create and drop that table. The function `warehouse.fn_validate_sales_orders` validates it. ABCDw discovers dependencies from SQL metadata when downstream views read upstream output tables.

```mermaid
flowchart TD
    Source["ERP remote source"] --> Import["Import orders transformation"]
    Import --> Orders["Sales orders transformation"]
    Import --> Customers["Customer activity transformation"]
```

External imports use linked servers on SQL Server or foreign tables on PostgreSQL. The refresh worker runs transformations in dependency order. If an import fails, the worker keeps its last successful output, skips its dependents for that run, and records the failure. Consumers can still read the last published data.

## Who uses it

| Role | What they do |
| --- | --- |
| **System Administrator** | Select the engine, configure database connections and import sources, and assign access. |
| **System Engineer** | Author the ontology and SQL views, map business concepts to outputs, run refreshes, and trace failures. |
| **Consumer** | Find business definitions, inspect lineage and freshness, and preview or query authorized data through ABCDw, SQL, or BI tools. |

## Running the tests

The tests need the .NET 10 SDK. The engine tests also need Docker running, because they start throwaway PostgreSQL and SQL Server containers.

```bash
dotnet test --solution AbcDw.slnx
```

## Project status

This README describes the target architecture. The first milestone is to import sales orders, refresh a downstream transformation, and browse the mapped **Sales Order** population on both engines.
