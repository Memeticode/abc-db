namespace AbcDw;

/// <summary>What the database does to the rows that refer to a row when that row is deleted.</summary>
public enum SqlForeignKeyAction
{
    /// <summary>The delete is refused while any row still refers to the row.</summary>
    NoAction,

    /// <summary>The rows that refer to the row are deleted with it.</summary>
    Cascade,
}
