using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Common.Errors;
using MySetu.FormEngine.Application.Security;

namespace MySetu.FormEngine.Infrastructure.Services;

/// <summary>
/// Reads the caller's identity from the ClaimsPrincipal that the JWT middleware has
/// already validated. Nothing is read from a header or body: the client cannot
/// assert who it is or what it may do.
///
/// Claim types are the short JWT names this engine issues (see JwtClaimNames). The
/// long WS-* names are accepted as a fallback so a token minted by an external
/// issuer that does map them still resolves.
/// </summary>
public sealed class CurrentUser : ICurrentUser
{
    private readonly IHttpContextAccessor _accessor;

    public CurrentUser(IHttpContextAccessor accessor) => _accessor = accessor;

    private ClaimsPrincipal? Principal => _accessor.HttpContext?.User;

    public Guid? UserId
    {
        get
        {
            string? raw = Principal?.FindFirstValue(JwtClaimNames.Subject)
                          ?? Principal?.FindFirstValue(ClaimTypes.NameIdentifier);

            return Guid.TryParse(raw, out Guid id) ? id : null;
        }
    }

    public string? UserName =>
        Principal?.FindFirstValue(JwtClaimNames.Name)
        ?? Principal?.FindFirstValue(ClaimTypes.Name);

    public string? Email =>
        Principal?.FindFirstValue(JwtClaimNames.Email)
        ?? Principal?.FindFirstValue(ClaimTypes.Email);

    public bool IsAuthenticated => Principal?.Identity?.IsAuthenticated ?? false;

    public IReadOnlyCollection<string> Roles
    {
        get
        {
            if (Principal is null)
            {
                return [];
            }

            string[] roles = Principal.FindAll(JwtClaimNames.Role).Select(c => c.Value).ToArray();

            return roles.Length > 0
                ? roles
                : Principal.FindAll(ClaimTypes.Role).Select(c => c.Value).ToArray();
        }
    }

    public IReadOnlyCollection<string> Permissions =>
        Principal?.FindAll(Application.Security.Permissions.ClaimType)
            .Select(c => c.Value)
            .ToArray() ?? [];

    public bool HasPermission(string permission) =>
        Principal?.HasClaim(Application.Security.Permissions.ClaimType, permission) ?? false;

    /// <summary>
    /// Uses the principal's own RoleClaimType (configured to the short "role" name),
    /// with a direct claim comparison as a fallback.
    /// </summary>
    public bool IsInRole(string role)
    {
        if (Principal is null)
        {
            return false;
        }

        return Principal.IsInRole(role)
               || Roles.Contains(role, StringComparer.OrdinalIgnoreCase);
    }

    public Guid RequireUserId()
        => UserId ?? throw new AppException(
            "unauthenticated",
            "No authenticated user on this request.",
            ErrorKind.Unauthorized);
}

public sealed class SystemDateTimeProvider : IDateTimeProvider
{
    public DateTimeOffset UtcNow => DateTimeOffset.UtcNow;
}
