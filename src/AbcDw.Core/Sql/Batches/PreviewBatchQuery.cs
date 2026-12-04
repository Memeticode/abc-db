namespace AbcDw;

/// <summary>
/// Works out what a batch of commands would do, without changing the database.
/// </summary>
/// <param name="Commands">The commands to preview, in order, as they would be given to <see cref="BatchCommand"/>.</param>
/// <remarks>
/// The preview is a real trial run: the engine runs the commands in a transaction and then
/// undoes it. So the preview shows the exact SQL statements each command needs against the
/// database as it is now, and it catches the same failures a real run would hit, such as a
/// view that selects a missing column. A failure is reported in the answer, not thrown.
/// While the trial runs, it briefly holds the same locks a real run would.
/// </remarks>
public sealed record PreviewBatchQuery(IReadOnlyList<ISqlCommand> Commands) : ISqlQuery<SqlBatchPreview>;
