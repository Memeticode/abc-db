namespace AbcDb;

/// <summary>One column to order rows by.</summary>
/// <param name="Column">The column to sort on. JSON and binary columns cannot be sorted.</param>
/// <param name="Descending">True to sort from largest to smallest.</param>
/// <remarks>Null sorts as the smallest value: first when ascending, last when descending.</remarks>
public sealed record SqlSort(SqlColumnName Column, bool Descending = false);
