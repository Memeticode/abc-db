using Microsoft.AspNetCore.Http;

namespace AbcDw.Server;

/// <summary>Works out who is making a request.</summary>
/// <remarks>
/// There is no sign-in yet, so every request is made by <see cref="NoAuthUser"/>. Once the
/// host authenticates requests, the signed-in user's name is used, with no change to the endpoints.
/// The user is never taken from anything the client can set freely, such as a header or the body.
/// </remarks>
internal static class ApiUser
{
    /// <summary>The user every request is attributed to while there is no sign-in.</summary>
    public const string NoAuthUser = "test_user_no_auth";

    /// <summary>The context for an operation run on behalf of a request.</summary>
    /// <param name="http">The request.</param>
    /// <param name="comment">Why the user is making the change, when they said so.</param>
    public static SqlContext Context(HttpContext http, string? comment = null) =>
        new() { User = Describe(http).Name, Comment = comment };

    /// <summary>Who is making a request, and whether they signed in.</summary>
    public static UserDto Describe(HttpContext http) =>
        http.User.Identity is { IsAuthenticated: true, Name: { Length: > 0 } name }
            ? new UserDto(name, IsSignedIn: true)
            : new UserDto(NoAuthUser, IsSignedIn: false);
}

/// <summary>The user a request is made by.</summary>
/// <param name="Name">The name that changes made by this user are recorded under.</param>
/// <param name="IsSignedIn">False while there is no sign-in and every request shares one name.</param>
public sealed record UserDto(string Name, bool IsSignedIn);
