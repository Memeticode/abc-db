# AbcDw

AbcDw is an all-in-one, self-hosted data warehouse with a business ontology and a semantic mapping layer. Its goal is to let an analyst start with a concept such as **Sales Order**, read its definition, find the table and key that represent an order, and see when the data was last refreshed.

## Architecture

Each deployment uses two databases on one engine, either PostgreSQL or SQL Server 2025 or later. A planned ASP.NET Core host will serve the web UI and API, resolve catalog mappings, and run warehouse refreshes.

The `AbcDw.Core` project holds the catalog definitions, the data transformation model, and the shared SQL commands and queries. [AbcDw repository](https://github.com/Memeticode/abc-dw)

```mermaid
flowchart TD
    Clients["Web UI and CLI"] -->|request Sales Order members| Host["AbcDw host"]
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
        Reference["reference schema"]
        Transform -->|materializes into| Warehouse
        Transform -->|reads lookup values| Reference
        Warehouse -.->|can reference by foreign key| Reference
    end
    Host -->|inspects input views| Transform
    Host -->|3. Query the mapped output table| Warehouse
```

| Database | Responsibility |
| --- | --- |
| `AbcDwCatalog` | The `ontology` schema defines populations, relations, and rules. Population subset relationships form a directed acyclic graph (DAG). The `mapping` schema connects these definitions to warehouse data through transformation IDs, member keys, relation endpoint keys, and rule validation views. |
| `AbcDwData` | The `transform` schema holds input views and maintenance procedures. The `warehouse` schema holds published tables and validation functions. The `reference` schema holds shared lookup tables such as `reference.currencies`. |

For example, when a consumer asks for **Sales Order** members, the host looks up the population in `ontology` and reads its binding from `mapping`. The binding identifies the `sales_orders` transformation and its `order_id` member key. The host resolves the transformation to its published output table, queries that table on the warehouse connection, and returns the order IDs to the consumer.

## Transformations and refresh

Engineers author input views in native SQL. All six SQL object names derive from a stable transformation ID. The optional name supplies its display label. For ID `sales_orders`, the load procedure `transform.up_load_sales_orders` materializes `transform.v_input_sales_orders` into `warehouse.sales_orders`. The procedures `transform.up_create_sales_orders` and `transform.up_delete_sales_orders` create and drop that table. The function `warehouse.fn_validate_sales_orders` validates it. AbcDw can inspect SQL metadata to find the objects a view reads directly.

```mermaid
flowchart TD
    Source["ERP remote source"] --> Import["Import orders transformation"]
    Import --> Orders["Sales orders transformation"]
    Import --> Customers["Customer activity transformation"]
```

The import design uses linked servers on SQL Server or foreign tables on PostgreSQL. The planned refresh worker will run transformations in dependency order. If an import fails, it will record the failure and skip dependent refreshes so consumers can still read the last published data.

## Who uses it

| Role | What they do |
| --- | --- |
| **System Administrator** | Select the engine, configure database connections and import sources, and assign access. |
| **System Engineer** | Author the ontology and SQL views, map business concepts to outputs, run refreshes, and trace failures. |
| **Consumer** | Find business definitions, inspect lineage and freshness, and preview or query authorized data through AbcDw, SQL, or BI tools. |

## Project status

Both SQL providers support transactional batches, preview, indexes, foreign keys, and table triggers. Reference-data management, the transformation controller, refresh scheduling, and the host are planned. The first end-to-end milestone is to import sales orders, refresh a downstream transformation, and browse the mapped **Sales Order** population on both engines.
