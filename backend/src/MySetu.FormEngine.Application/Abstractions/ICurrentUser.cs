namespace MySetu.FormEngine.Application.Abstractions;

/// <summary>
/// The authenticated caller, read from the validated JWT on the server side only.
/// Nothing here ever comes from a request body or header that Angular controls —
/// the client's idea of "who am I" is never trusted for authorization.
/// </summary>
public interface ICurrentUser
{
    Guid? UserId { get; }
    string? UserName { get; }
    string? Email { get; }
    bool IsAuthenticated { get; }
    IReadOnlyCollection<string> Roles { get; }

    /// <summary>Permission claims on the validated token — the authoritative set.</summary>
    IReadOnlyCollection<string> Permissions { get; }

    bool IsInRole(string role);

    /// <summary>
    /// For checks inside a service, where the decision depends on data rather than
    /// on the route (for example: read any submission, or only your own).
    /// </summary>
    bool HasPermission(string permission);

    /// <summary>Throws if unauthenticated; use where a user id is structurally required.</summary>
    Guid RequireUserId();
}

/// <summary>Injected everywhere instead of DateTimeOffset.UtcNow so time is testable.</summary>
public interface IDateTimeProvider
{
    DateTimeOffset UtcNow { get; }
}
