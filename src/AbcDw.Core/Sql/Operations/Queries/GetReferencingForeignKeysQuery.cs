namespace AbcDw;

/// <summary>
/// Lists the foreign keys that refer to a table, from any table including itself. While there
/// are any, the table cannot be dropped.
/// </summary>
/// <param name="Table">The table referred to.</param>
/// <remarks>
/// The answer is ordered by the referring table's schema and name, then by foreign key name.
/// It is empty when the table does not exist. Foreign keys that <see cref="SqlForeignKey"/>
/// cannot describe are left out.
/// </remarks>
public sealed record GetReferencingForeignKeysQuery(SqlObjectName Table)
    : ISqlQuery<IReadOnlyList<SqlForeignKeyReference>>;

/// <summary>A foreign key together with the table it is on.</summary>
/// <param name="Table">The table whose rows refer to another table.</param>
/// <param name="ForeignKey">The foreign key.</param>
public sealed record SqlForeignKeyReference(SqlObjectName Table, SqlForeignKey ForeignKey);
