namespace AbcDb;

/// <summary>
/// Runs several commands in order as one unit. Either every command is applied, or, when one
/// fails, none is: the database is left exactly as it was before the batch started.
/// </summary>
/// <param name="Commands">
/// The commands to run, in order. A later command sees the changes made by earlier ones.
/// A batch inside the list is run as part of this one.
/// </param>
/// <remarks>
/// A failed batch throws <see cref="SqlBatchException"/>, which names the command that failed
/// and why. Use <see cref="PreviewBatchQuery"/> to see what a batch would do before running it.
/// </remarks>
public sealed record BatchCommand(IReadOnlyList<ISqlCommand> Commands) : ISqlCommand
{
    /// <summary>
    /// Returns the commands as one flat list, with the commands of any nested batch put in its place.
    /// </summary>
    public IReadOnlyList<ISqlCommand> Flatten()
    {
        var flat = new List<ISqlCommand>();
        foreach (var command in Commands)
        {
            if (command is BatchCommand nested)
            {
                flat.AddRange(nested.Flatten());
            }
            else
            {
                flat.Add(command ?? throw new ArgumentException("A batch cannot contain a null command."));
            }
        }

        return flat;
    }
}
