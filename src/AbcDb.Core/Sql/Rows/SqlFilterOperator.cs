namespace AbcDb;

/// <summary>How a filter compares a column to its value.</summary>
public enum SqlFilterOperator
{
    /// <summary>The column equals the value. Rows where the column is null never match.</summary>
    Equal,

    /// <summary>The column differs from the value. Rows where the column is null match.</summary>
    NotEqual,

    LessThan,
    LessThanOrEqual,
    GreaterThan,
    GreaterThanOrEqual,

    /// <summary>The text column contains the value, ignoring case.</summary>
    Contains,

    /// <summary>The text column starts with the value, ignoring case.</summary>
    StartsWith,

    /// <summary>The column is null. The filter's value is ignored.</summary>
    IsNull,

    /// <summary>The column is not null. The filter's value is ignored.</summary>
    IsNotNull,
}
