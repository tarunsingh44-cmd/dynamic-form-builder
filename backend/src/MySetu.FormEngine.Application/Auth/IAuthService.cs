using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;

namespace MySetu.FormEngine.Application.Auth;

/// <summary>
/// Generic authentication use cases. There is exactly one of these for the whole
/// engine — no module ever gets its own auth path.
/// </summary>
public interface IAuthService
{
    Task<Result<AuthTokensDto>> LoginAsync(LoginRequest request, CancellationToken ct = default);

    Task<Result<AuthTokensDto>> RefreshAsync(RefreshRequest request, CancellationToken ct = default);

    Task<Result> LogoutAsync(string refreshToken, CancellationToken ct = default);

    Task<Result<CurrentUserDto>> GetCurrentUserAsync(CancellationToken ct = default);

    Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default);
}

/// <summary>User administration. Kept separate from IAuthService: different permission.</summary>
public interface IUserAdminService
{
    Task<Result<PagedResult<UserAdminDto>>> SearchAsync(PagedRequest request, CancellationToken ct = default);

    Task<Result<UserAdminDto>> CreateAsync(CreateUserRequest request, CancellationToken ct = default);

    Task<Result> SetActiveAsync(Guid userId, bool isActive, CancellationToken ct = default);

    Task<Result<IReadOnlyList<string>>> GetRoleNamesAsync(CancellationToken ct = default);

    // Phase 9 — the Users & Roles screen.

    Task<Result<UserAdminDto>> GetAsync(Guid userId, CancellationToken ct = default);

    /// <summary>
    /// Details, roles, reporting manager and active flag in one save. Refuses what
    /// would lock the organisation out: deactivating yourself, taking Administrator
    /// off yourself, or leaving no active administrator at all.
    /// </summary>
    Task<Result<UserAdminDto>> UpdateAsync(Guid userId, UpdateUserRequest request, CancellationToken ct = default);

    /// <summary>Sets a temporary password; the person must change it at next sign-in.</summary>
    Task<Result> ResetPasswordAsync(Guid userId, ResetPasswordRequest request, CancellationToken ct = default);

    // Phase 10 — the choices for a User field on a form. Open to anybody who can open
    // a form, not only to user administrators, and it returns names, not accounts.

    /// <summary>
    /// Active people, optionally only those holding <paramref name="roleId"/>, plus
    /// anybody in <paramref name="include"/> whatever their state — so a record that
    /// names somebody who has since left still shows their name.
    /// </summary>
    Task<Result<IReadOnlyList<PersonOptionDto>>> LookupPeopleAsync(
        Guid? roleId, IReadOnlyCollection<Guid> include, CancellationToken ct = default);

    /// <summary>Roles by id and name, for the builder's "only people holding" choice.</summary>
    Task<Result<IReadOnlyList<RoleOptionDto>>> LookupRolesAsync(CancellationToken ct = default);
}

/// <summary>
/// Phase 9 — roles and what each may do.
///
/// Roles are data, which is what lets an admin create "Fleet Manager" in the
/// morning and route a Vehicle Inspection to it in the afternoon. The one rule that
/// makes this safe to hand over: nobody can grant a permission they do not hold.
/// </summary>
public interface IRoleAdminService
{
    Task<Result<IReadOnlyList<RoleDto>>> ListAsync(CancellationToken ct = default);

    /// <summary>Every permission the engine knows, with a label and a sentence each.</summary>
    Result<IReadOnlyList<PermissionDto>> GetPermissionCatalog();

    Task<Result<RoleDto>> CreateAsync(SaveRoleRequest request, CancellationToken ct = default);

    Task<Result<RoleDto>> UpdateAsync(Guid roleId, SaveRoleRequest request, CancellationToken ct = default);

    /// <summary>Refused while anybody holds the role or any live approval step routes to it.</summary>
    Task<Result> DeleteAsync(Guid roleId, CancellationToken ct = default);
}

/// <summary>
/// Issues and validates tokens. Implemented in Infrastructure so the Application
/// layer carries no dependency on a JWT library.
/// </summary>
public interface ITokenService
{
    (string token, DateTimeOffset expiresAtUtc) CreateAccessToken(
        Guid userId,
        string userName,
        string email,
        IEnumerable<string> roles,
        IEnumerable<string> permissions);

    string CreateRefreshToken();
}
