using Microsoft.AspNetCore.Identity;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// ASP.NET Core Identity user with the few organisational attributes the engine
/// needs to resolve approvers. Deliberately thin: anything module-specific about a
/// person belongs in master data, not here.
/// </summary>
public class ApplicationUser : IdentityUser<Guid>
{
    public string FullName { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public string? EmployeeCode { get; set; }

    /// <summary>Line manager, used by workflow steps configured as "Reporting Manager".</summary>
    public Guid? ManagerId { get; set; }

    public bool IsActive { get; set; } = true;
    public bool MustChangePassword { get; set; }

    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset? LastLoginAtUtc { get; set; }

    public ApplicationUser? Manager { get; set; }
    public ICollection<RefreshToken> RefreshTokens { get; set; } = [];
}

/// <summary>
/// Roles are data. The four seeded roles are a convenience; admins add business
/// roles (Plant Head, HOD, Safety Officer of a unit) at runtime and wire them into
/// workflow steps without a deployment.
/// </summary>
public class ApplicationRole : IdentityRole<Guid>
{
    public string? Description { get; set; }

    /// <summary>Seeded engine roles cannot be renamed or deleted from the UI.</summary>
    public bool IsSystemRole { get; set; }
}
