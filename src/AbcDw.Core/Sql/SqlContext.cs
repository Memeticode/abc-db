namespace AbcDw;

/// <summary>
/// Who is running a command or query, and why. It travels with the operation, apart from what
/// the operation does.
/// </summary>
/// <remarks>
/// <para>
/// For a command, the context is made known to the database for as long as the command runs,
/// so that a trigger can record it: <see cref="ISqlDialect.ContextUser"/> and
/// <see cref="ISqlDialect.ContextComment"/> are the expressions that read it back. A batch has
/// one context for all of its commands.
/// </para>
/// <para>
/// A query takes a context too, so that reads can be attributed in the same way. Nothing reads
/// it yet, except that the trial run of a <see cref="PreviewBatchQuery"/> uses it as a command would.
/// </para>
/// <para>
/// The context is a statement by the caller, not something the database checks. Deciding who
/// the user is belongs to the code that calls the controller.
/// </para>
/// </remarks>
public sealed record SqlContext
{
    /// <summary>The longest <see cref="User"/> allowed, in characters.</summary>
    public const int MaxUserLength = 256;

    /// <summary>The longest <see cref="Comment"/> allowed, in characters.</summary>
    public const int MaxCommentLength = 2000;

    /// <summary>Who is running the operation, as the caller identifies them. Null when not known.</summary>
    /// <exception cref="ArgumentException">The value is longer than <see cref="MaxUserLength"/>.</exception>
    public string? User
    {
        get;
        init => field = Checked(value, MaxUserLength, nameof(User));
    }

    /// <summary>Why the operation is run, in the user's words. Null when no reason was given.</summary>
    /// <exception cref="ArgumentException">The value is longer than <see cref="MaxCommentLength"/>.</exception>
    public string? Comment
    {
        get;
        init => field = Checked(value, MaxCommentLength, nameof(Comment));
    }

    /// <summary>True when the context says nothing.</summary>
    public bool IsEmpty => User is null && Comment is null;

    /// <summary>Treats text that is empty or only spaces as not given, and refuses text that is too long.</summary>
    private static string? Checked(string? value, int maxLength, string name)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return null;
        }

        return value.Length <= maxLength
            ? value
            : throw new ArgumentException(
                $"The context's {name} has {value.Length} characters. The most allowed is {maxLength}.", name);
    }
}
