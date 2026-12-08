using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Domain.Enums;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// Phase 9 — roles and their permissions, as data an administrator edits.
///
/// This is what lets somebody create "Fleet Manager" and route a Vehicle Inspection
/// to it without a developer. Permissions stay where Phase 1 put them — role claims
/// of type "perm" — so nothing about how a token is issued or checked changes; the
/// token a person gets at their next sign-in simply reflects what is here.
///
/// The rules:
///  - Administrator is locked: always every permission, never renamed or deleted.
///    It is the one role nobody can accidentally lock everybody out of.
///  - The other seeded roles keep their names (the seed and the docs refer to them)
///    but their permissions are editable.
///  - Nobody can grant a permission they do not hold.
///  - A role cannot be deleted while anybody holds it or a live approval step
///    routes to it — the route would stop being executable.
/// </summary>
public sealed class RoleAdminService : IRoleAdminService
{
    private readonly AppDbContext _db;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly ICurrentUser _currentUser;

    public RoleAdminService(AppDbContext db, RoleManager<ApplicationRole> roles, ICurrentUser currentUser)
    {
        _db = db;
        _roles = roles;
        _currentUser = currentUser;
    }

    public async Task<Result<IReadOnlyList<RoleDto>>> ListAsync(CancellationToken ct = default)
    {
        List<ApplicationRole> roles = await _db.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<RoleDto>>(await ToDtosAsync(roles, ct));
    }

    public Result<IReadOnlyList<PermissionDto>> GetPermissionCatalog()
        => Result.Success<IReadOnlyList<PermissionDto>>(PermissionCatalog.All
            .Select(p => new PermissionDto
            {
                Code = p.Code,
                Group = p.Group,
                Label = p.Label,
                Description = p.Description
            })
            .ToList());

    public async Task<Result<RoleDto>> CreateAsync(SaveRoleRequest request, CancellationToken ct = default)
    {
        string name = request.Name.Trim();

        if (await CheckNameAsync(name, exceptId: null, ct) is AppError badName)
        {
            return Result<RoleDto>.Failure(badName);
        }

        if (CheckPermissions(request.Permissions, out List<string> permissions) is AppError badPermissions)
        {
            return Result<RoleDto>.Failure(badPermissions);
        }

        ApplicationRole role = new()
        {
            // Set here rather than left to EF, because the permission rows below
            // need it before anything has been saved.
            Id = Guid.NewGuid(),
            Name = name,
            NormalizedName = _roles.NormalizeKey(name),
            Description = Trim(request.Description),
            IsSystemRole = false,
            ConcurrencyStamp = Guid.NewGuid().ToString()
        };

        // The role and its permissions in ONE save — a role never exists, even for a
        // moment, without the permissions it was created with.
        _db.Roles.Add(role);

        foreach (string permission in permissions)
        {
            _db.RoleClaims.Add(new IdentityRoleClaim<Guid>
            {
                RoleId = role.Id,
                ClaimType = Permissions.ClaimType,
                ClaimValue = permission
            });
        }

        await _db.SaveChangesAsync(ct);

        return Result.Success((await ToDtosAsync([role], ct))[0]);
    }

    public async Task<Result<RoleDto>> UpdateAsync(
        Guid roleId,
        SaveRoleRequest request,
        CancellationToken ct = default)
    {
        ApplicationRole? role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct);

        if (role is null)
        {
            return Result<RoleDto>.Failure(NotFound());
        }

        if (IsAdministrator(role))
        {
            return Result<RoleDto>.Failure(new AppError(
                "role_locked",
                "Administrator always holds every permission and cannot be changed.",
                ErrorKind.Validation));
        }

        string name = request.Name.Trim();

        // Seeded roles keep their names: the seed data, the docs and every
        // installation's habits refer to them by name.
        if (role.IsSystemRole && !string.Equals(role.Name, name, StringComparison.Ordinal))
        {
            return Result<RoleDto>.Failure(Field("name",
                $"'{role.Name}' is a built-in role and keeps its name. Its permissions can still be changed."));
        }

        if (await CheckNameAsync(name, exceptId: roleId, ct) is AppError badName)
        {
            return Result<RoleDto>.Failure(badName);
        }

        if (CheckPermissions(request.Permissions, out List<string> permissions) is AppError badPermissions)
        {
            return Result<RoleDto>.Failure(badPermissions);
        }

        // An empty built-in role is quietly given its defaults back on the next
        // restart (the seeder treats "no permissions" as "never configured"), so
        // saving one would look like it worked and then undo itself.
        if (role.IsSystemRole && permissions.Count == 0)
        {
            return Result<RoleDto>.Failure(Field("permissions",
                "A built-in role must keep at least one permission."));
        }

        List<IdentityRoleClaim<Guid>> existing = await _db.RoleClaims
            .Where(c => c.RoleId == roleId && c.ClaimType == Permissions.ClaimType)
            .ToListAsync(ct);

        HashSet<string> had = existing
            .Select(c => c.ClaimValue ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        // Only what is being ADDED needs the caller to hold it. Taking a permission
        // away from a role is never an escalation.
        List<string> adding = permissions.Where(p => !had.Contains(p)).ToList();

        if (CheckGrantable(adding) is AppError tooMuch)
        {
            return Result<RoleDto>.Failure(tooMuch);
        }

        role.Name = name;
        role.NormalizedName = _roles.NormalizeKey(name);
        role.Description = Trim(request.Description);
        role.ConcurrencyStamp = Guid.NewGuid().ToString();

        _db.RoleClaims.RemoveRange(existing.Where(c => !permissions.Contains(c.ClaimValue ?? string.Empty,
            StringComparer.OrdinalIgnoreCase)));

        foreach (string permission in adding)
        {
            _db.RoleClaims.Add(new IdentityRoleClaim<Guid>
            {
                RoleId = roleId,
                ClaimType = Permissions.ClaimType,
                ClaimValue = permission
            });
        }

        await _db.SaveChangesAsync(ct);

        return Result.Success((await ToDtosAsync([role], ct))[0]);
    }

    public async Task<Result> DeleteAsync(Guid roleId, CancellationToken ct = default)
    {
        ApplicationRole? role = await _db.Roles.FirstOrDefaultAsync(r => r.Id == roleId, ct);

        if (role is null)
        {
            return Result.Failure(NotFound());
        }

        if (role.IsSystemRole)
        {
            return Result.Failure(new AppError(
                "role_builtin",
                $"'{role.Name}' is a built-in role and cannot be deleted.",
                ErrorKind.Validation));
        }

        (int users, int steps, int openTasks) = await UsageAsync(roleId, ct);

        // Phase 10 — a User field that offers only this role's people.
        int fields = await _db.FormFields.AsNoTracking().CountAsync(f => f.UserRoleId == roleId, ct);

        if (users > 0 || steps > 0 || openTasks > 0 || fields > 0)
        {
            List<string> reasons = [];
            if (users > 0) reasons.Add($"{users} user(s) hold it");
            if (steps > 0) reasons.Add($"{steps} approval step(s) route to it");
            if (openTasks > 0) reasons.Add($"{openTasks} approval(s) are waiting on it");
            if (fields > 0) reasons.Add($"{fields} form field(s) offer only its people");

            return Result.Failure(new AppError(
                "role_in_use",
                $"'{role.Name}' is still in use: {string.Join(", ", reasons)}. Move them to another role first.",
                ErrorKind.Conflict));
        }

        List<IdentityRoleClaim<Guid>> claims = await _db.RoleClaims
            .Where(c => c.RoleId == roleId)
            .ToListAsync(ct);

        _db.RoleClaims.RemoveRange(claims);
        _db.Roles.Remove(role);

        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<List<RoleDto>> ToDtosAsync(List<ApplicationRole> roles, CancellationToken ct)
    {
        Guid[] ids = roles.Select(r => r.Id).ToArray();

        var claims = await _db.RoleClaims
            .AsNoTracking()
            .Where(c => ids.Contains(c.RoleId) && c.ClaimType == Permissions.ClaimType && c.ClaimValue != null)
            .Select(c => new { c.RoleId, c.ClaimValue })
            .ToListAsync(ct);

        Dictionary<Guid, int> userCounts = await _db.UserRoles
            .AsNoTracking()
            .Where(ur => ids.Contains(ur.RoleId))
            .GroupBy(ur => ur.RoleId)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        Dictionary<Guid, int> stepCounts = await _db.WorkflowSteps
            .AsNoTracking()
            .Where(s => !s.IsRetired && s.ApproverRoleId != null && ids.Contains(s.ApproverRoleId.Value))
            .GroupBy(s => s.ApproverRoleId!.Value)
            .Select(g => new { g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.Key, x => x.Count, ct);

        // Order the permissions as the catalogue does, so the screen and the API
        // agree about what "the same list" looks like.
        List<string> order = PermissionCatalog.All.Select(p => p.Code).ToList();

        return roles.Select(role =>
        {
            bool locked = IsAdministrator(role);
            int users = userCounts.GetValueOrDefault(role.Id);
            int steps = stepCounts.GetValueOrDefault(role.Id);

            return new RoleDto
            {
                Id = role.Id,
                Name = role.Name ?? string.Empty,
                Description = role.Description,
                IsSystemRole = role.IsSystemRole,
                IsLocked = locked,
                Permissions = locked
                    ? [.. Permissions.All]
                    : claims
                        .Where(c => c.RoleId == role.Id)
                        .Select(c => c.ClaimValue!)
                        .Distinct(StringComparer.OrdinalIgnoreCase)
                        .OrderBy(code => order.IndexOf(code) is int i && i >= 0 ? i : int.MaxValue)
                        .ToList(),
                UserCount = users,
                StepCount = steps,
                CanDelete = !role.IsSystemRole && users == 0 && steps == 0
            };
        }).ToList();
    }

    private async Task<(int Users, int Steps, int OpenTasks)> UsageAsync(Guid roleId, CancellationToken ct)
    {
        int users = await _db.UserRoles.CountAsync(ur => ur.RoleId == roleId, ct);

        int steps = await _db.WorkflowSteps
            .CountAsync(s => !s.IsRetired && s.ApproverRoleId == roleId, ct);

        // A retired step can still have approvals waiting on its role, from before
        // the route was edited. Deleting the role would strand them.
        int openTasks = await _db.ApprovalTasks
            .CountAsync(t => t.ApproverRoleId == roleId
                             && (t.Status == ApprovalTaskStatus.Pending
                                 || t.Status == ApprovalTaskStatus.Waiting), ct);

        return (users, steps, openTasks);
    }

    private async Task<AppError?> CheckNameAsync(string name, Guid? exceptId, CancellationToken ct)
    {
        if (name.Length < 2)
        {
            return Field("name", "A role name needs at least two characters.");
        }

        string? normalized = _roles.NormalizeKey(name);

        bool taken = await _db.Roles
            .AnyAsync(r => r.NormalizedName == normalized && (exceptId == null || r.Id != exceptId), ct);

        return taken
            ? new AppError("duplicate_role", $"A role called '{name}' already exists.", ErrorKind.Conflict,
                new Dictionary<string, string[]> { ["name"] = [$"A role called '{name}' already exists."] })
            : null;
    }

    /// <summary>Only codes the engine knows, each once, in the catalogue's order.</summary>
    private static AppError? CheckPermissions(IEnumerable<string> requested, out List<string> permissions)
    {
        List<string> cleaned = requested
            .Select(p => p.Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        List<string> unknown = cleaned
            .Where(p => !Permissions.All.Contains(p, StringComparer.OrdinalIgnoreCase))
            .ToList();

        // The engine's own spelling, whatever case arrived.
        permissions = Permissions.All
            .Where(p => cleaned.Contains(p, StringComparer.OrdinalIgnoreCase))
            .ToList();

        return unknown.Count == 0
            ? null
            : Field("permissions", $"Unknown permission(s): {string.Join(", ", unknown)}.");
    }

    private AppError? CheckGrantable(IEnumerable<string> adding)
    {
        List<string> missing = adding.Where(p => !_currentUser.HasPermission(p)).ToList();

        return missing.Count == 0
            ? null
            : new AppError(
                "cannot_grant",
                $"You can only give a role permissions you hold yourself. You do not hold: {string.Join(", ", missing)}.",
                ErrorKind.Forbidden,
                new Dictionary<string, string[]> { ["permissions"] = [$"You do not hold: {string.Join(", ", missing)}."] });
    }

    private static bool IsAdministrator(ApplicationRole role)
        => role.IsSystemRole && string.Equals(role.Name, AppRoles.Administrator, StringComparison.OrdinalIgnoreCase);

    private static AppError NotFound() => new("not_found", "That role was not found.", ErrorKind.NotFound);

    private static AppError Field(string field, string message)
        => new("invalid_role", message, ErrorKind.Validation,
            new Dictionary<string, string[]> { [field] = [message] });

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
