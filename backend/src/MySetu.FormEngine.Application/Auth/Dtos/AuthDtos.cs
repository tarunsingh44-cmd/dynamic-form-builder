using System.ComponentModel.DataAnnotations;

namespace MySetu.FormEngine.Application.Auth.Dtos;

public sealed class LoginRequest
{
    [Required, MaxLength(256)]
    public string UserName { get; set; } = string.Empty;

    [Required, MaxLength(200), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;
}

public sealed class RefreshRequest
{
    [Required, MaxLength(200)]
    public string RefreshToken { get; set; } = string.Empty;
}

public sealed class ChangePasswordRequest
{
    [Required, MaxLength(200), DataType(DataType.Password)]
    public string CurrentPassword { get; set; } = string.Empty;

    [Required, MinLength(8), MaxLength(200), DataType(DataType.Password)]
    public string NewPassword { get; set; } = string.Empty;
}

public sealed class CreateUserRequest
{
    [Required, MaxLength(256)]
    public string UserName { get; set; } = string.Empty;

    [Required, EmailAddress, MaxLength(256)]
    public string Email { get; set; } = string.Empty;

    [Required, MaxLength(150)]
    public string FullName { get; set; } = string.Empty;

    [MaxLength(150)]
    public string? Department { get; set; }

    [MaxLength(150)]
    public string? Designation { get; set; }

    [Required, MinLength(8), MaxLength(200), DataType(DataType.Password)]
    public string Password { get; set; } = string.Empty;

    /// <summary>Role names; validated against the roles table, not against constants.</summary>
    public List<string> Roles { get; set; } = [];

    /// <summary>Phase 9. Optional, so callers written before it still work.</summary>
    [MaxLength(50)]
    public string? EmployeeCode { get; set; }

    /// <summary>Phase 9. The reporting manager; optional.</summary>
    public Guid? ManagerId { get; set; }
}

public sealed class AuthTokensDto
{
    public string AccessToken { get; set; } = string.Empty;
    public string RefreshToken { get; set; } = string.Empty;
    public DateTimeOffset AccessTokenExpiresAtUtc { get; set; }
    public string TokenType { get; set; } = "Bearer";
    public CurrentUserDto User { get; set; } = new();
}

/// <summary>
/// What Angular is allowed to know about the caller. Roles and permissions are
/// echoed here purely to drive UI affordances — the server re-checks every one of
/// them on every request.
/// </summary>
public sealed class CurrentUserDto
{
    public Guid Id { get; set; }
    public string UserName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string? Designation { get; set; }
    public List<string> Roles { get; set; } = [];
    public List<string> Permissions { get; set; } = [];
    public bool MustChangePassword { get; set; }
}
