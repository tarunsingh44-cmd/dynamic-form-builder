using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Application.Auth.Dtos;

// ---------------------------------------------------------------------------
// USERS — Phase 9
// ---------------------------------------------------------------------------

/// <summary>
/// A user as the administration screen sees them. A superset of
/// <see cref="CurrentUserDto"/>'s identity fields, so anything that read the list
/// before Phase 9 still finds what it read.
/// </summary>
public sealed class UserAdminDto
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public string? EmployeeCode { get; set; }

    /// <summary>Who a "reporting manager" approval step resolves to for this person.</summary>
    public Guid? ManagerId { get; set; }
    public string? ManagerName { get; set; }

    public bool IsActive { get; set; }
    public bool MustChangePassword { get; set; }

    public List<string> Roles { get; set; } = [];

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastLoginAtUtc { get; set; }

    /// <summary>
    /// True for the person looking at the list. The screen uses it to grey out
    /// "deactivate" on their own row; the server refuses it regardless.
    /// </summary>
    public bool IsCurrentUser { get; set; }
}

public sealed class UpdateUserRequest
{
    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? Department { get; set; }

    [MaxLength(150)]
    public string? Designation { get; set; }

    [MaxLength(50)]
    public string? EmployeeCode { get; set; }

    public Guid? ManagerId { get; set; }

    public bool IsActive { get; set; } = true;

    /// <summary>Role names, validated against the roles table. The list REPLACES the current one.</summary>
    public List<string> Roles { get; set; } = [];
}

public sealed class ResetPasswordRequest
{
    /// <summary>A temporary password. The person must change it at their next sign-in.</summary>
    [Required, MinLength(8), MaxLength(200), DataType(DataType.Password)]
    public string NewPassword { get; set; } = string.Empty;
}

// ---------------------------------------------------------------------------
// ROLES — Phase 9
// ---------------------------------------------------------------------------

public sealed class RoleDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Description { get; set; }

    /// <summary>Seeded by the engine. Cannot be renamed or deleted.</summary>
    public bool IsSystemRole { get; set; }

    /// <summary>
    /// Administrator. Its permissions are always every permission and cannot be
    /// edited — the one role nobody can accidentally lock everybody out of.
    /// </summary>
    public bool IsLocked { get; set; }

    public List<string> Permissions { get; set; } = [];

    public int UserCount { get; set; }

    /// <summary>Live approval steps that route to this role.</summary>
    public int StepCount { get; set; }

    /// <summary>Computed server-side. The screen obeys it; the server re-checks on delete.</summary>
    public bool CanDelete { get; set; }
}

public sealed class SaveRoleRequest
{
    [Required, MinLength(2), MaxLength(100)]
    public string Name { get; set; } = string.Empty;

    [MaxLength(300)]
    public string? Description { get; set; }

    /// <summary>Permission codes. The list REPLACES the role's current permissions.</summary>
    public List<string> Permissions { get; set; } = [];
}

public sealed class PermissionDto
{
    public string Code { get; set; } = string.Empty;
    public string Group { get; set; } = string.Empty;
    public string Label { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
}

/// <summary>Phase 10 — one choice in a User field. A name to pick, not an account to manage.</summary>
public sealed class PersonOptionDto
{
    public Guid Id { get; set; }
    public string FullName { get; set; } = string.Empty;
    public string UserName { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public bool IsActive { get; set; }
}

/// <summary>Phase 10 — a role as the builder's User-field settings list it.</summary>
public sealed class RoleOptionDto
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
}
