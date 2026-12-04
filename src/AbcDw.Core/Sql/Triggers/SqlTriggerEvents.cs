namespace AbcDw;

/// <summary>The kinds of change to a table that can run a trigger. They can be combined.</summary>
[Flags]
public enum SqlTriggerEvents
{
    /// <summary>No kind of change. A trigger needs at least one.</summary>
    None = 0,

    /// <summary>Rows were added.</summary>
    Insert = 1,

    /// <summary>Rows were changed.</summary>
    Update = 2,

    /// <summary>Rows were removed.</summary>
    Delete = 4,

    /// <summary>Rows were added, changed, or removed.</summary>
    All = Insert | Update | Delete,
}
