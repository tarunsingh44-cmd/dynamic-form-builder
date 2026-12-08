using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// User administration used by the Admin area. Role names are validated against the
/// roles table so an admin can invent business roles without code changes, but
/// cannot assign a role that does not exist.
///
/// Phase 9 adds editing, password resets and the reporting manager, and with them
/// three rules that make it safe to hand this screen to somebody other than the
/// original administrator:
///
///  - nobody can give out a permission they do not hold themselves — not through a
///    role they assign, and not by taking over a more powerful account;
///  - nobody can deactivate themselves or take Administrator off themselves;
///  - the last active administrator stays an active administrator.
/// </summary>
public sealed class UserAdminService : IUserAdminService
{
    private static readonly HashSet<string> SortableColumns =
        new(StringComparer.OrdinalIgnoreCase) { "userName", "fullName", "email", "department", "createdAtUtc" };

    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly AppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public UserAdminService(
        UserManager<ApplicationUser> users,
        RoleManager<ApplicationRole> roles,
        AppDbContext db,
        ICurrentUser currentUser,
        IDateTimeProvider clock)
    {
        _users = users;
        _roles = roles;
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<Result<PagedResult<UserAdminDto>>> SearchAsync(
        PagedRequest request,
        CancellationToken ct = default)
    {
        IQueryable<ApplicationUser> query = _users.Users.AsNoTracking();

        if (!string.IsNullOrWhiteSpace(request.Search))
        {
            // Phase 12A — lower-cased and matched with LIKE on lower(column): case-insensitive
            // on every database, where ILIKE was PostgreSQL only.
            string term = $"%{request.Search.Trim().ToLowerInvariant()}%";
            query = query.Where(u =>
                EF.Functions.Like(u.UserName!.ToLower(), term) ||
                EF.Functions.Like(u.FullName.ToLower(), term) ||
                EF.Functions.Like(u.Email!.ToLower(), term) ||
                (u.Department != null && EF.Functions.Like(u.Department.ToLower(), term)));
        }

        // Sorting is allow-listed: an arbitrary client string never reaches the query.
        string sortBy = request.SortBy is not null && SortableColumns.Contains(request.SortBy)
            ? request.SortBy
            : "fullName";

        query = (sortBy.ToLowerInvariant(), request.SortDescending) switch
        {
            ("username", false) => query.OrderBy(u => u.UserName),
            ("username", true) => query.OrderByDescending(u => u.UserName),
            ("email", false) => query.OrderBy(u => u.Email),
            ("email", true) => query.OrderByDescending(u => u.Email),
            ("department", false) => query.OrderBy(u => u.Department),
            ("department", true) => query.OrderByDescending(u => u.Department),
            ("createdatutc", false) => query.OrderBy(u => u.CreatedAtUtc),
            ("createdatutc", true) => query.OrderByDescending(u => u.CreatedAtUtc),
            (_, true) => query.OrderByDescending(u => u.FullName),
            _ => query.OrderBy(u => u.FullName)
        };

        int total = await query.CountAsync(ct);

        List<ApplicationUser> page = await query
            .Skip(request.Skip)
            .Take(request.PageSize)
            .ToListAsync(ct);

        List<UserAdminDto> items = await ToDtosAsync(page, ct);

        return Result.Success(new PagedResult<UserAdminDto>(items, total, request.Page, request.PageSize));
    }

    public async Task<Result<UserAdminDto>> GetAsync(Guid userId, CancellationToken ct = default)
    {
        ApplicationUser? user = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.Id == userId, ct);

        return user is null
            ? Result<UserAdminDto>.Failure(NotFound())
            : Result.Success((await ToDtosAsync([user], ct))[0]);
    }

    public async Task<Result<UserAdminDto>> CreateAsync(
        CreateUserRequest request,
        CancellationToken ct = default)
    {
        string userName = request.UserName.Trim();

        if (await _users.FindByNameAsync(userName) is not null)
        {
            return Result<UserAdminDto>.Failure(
                "duplicate_user", $"User '{userName}' already exists.", ErrorKind.Conflict);
        }

        List<string> requestedRoles = request.Roles
            .Select(r => r.Trim())
            .Where(r => r.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (requestedRoles.Count == 0)
        {
            requestedRoles.Add(AppRoles.Employee);
        }

        List<string> unknownRoles = [];
        foreach (string role in requestedRoles)
        {
            if (!await _roles.RoleExistsAsync(role))
            {
                unknownRoles.Add(role);
            }
        }

        if (unknownRoles.Count > 0)
        {
            return Result<UserAdminDto>.Failure(new AppError(
                "unknown_role",
                "One or more roles do not exist.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { [nameof(request.Roles)] = unknownRoles.ToArray() }));
        }

        // Phase 9 — the same two checks an edit makes.
        List<Guid> roleIds = await RoleIdsAsync(requestedRoles, ct);

        if (await CheckGrantableAsync(roleIds, ct) is AppError tooMuch)
        {
            return Result<UserAdminDto>.Failure(tooMuch);
        }

        if (await CheckManagerAsync(Guid.Empty, request.ManagerId, ct) is AppError badManager)
        {
            return Result<UserAdminDto>.Failure(badManager);
        }

        ApplicationUser user = new()
        {
            UserName = userName,
            Email = request.Email.Trim(),
            EmailConfirmed = true,
            FullName = request.FullName.Trim(),
            Department = request.Department?.Trim(),
            Designation = request.Designation?.Trim(),
            EmployeeCode = Trim(request.EmployeeCode),
            ManagerId = request.ManagerId,
            IsActive = true,
            MustChangePassword = true,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        IdentityResult created = await _users.CreateAsync(user, request.Password);
        if (!created.Succeeded)
        {
            return Result<UserAdminDto>.Failure(new AppError(
                "user_create_failed",
                "User could not be created.",
                ErrorKind.Validation,
                new Dictionary<string, string[]>
                {
                    [nameof(request.Password)] = created.Errors.Select(e => e.Description).ToArray()
                }));
        }

        await _users.AddToRolesAsync(user, requestedRoles);

        return await GetAsync(user.Id, ct);
    }

    public async Task<Result> SetActiveAsync(Guid userId, bool isActive, CancellationToken ct = default)
    {
        ApplicationUser? user = await _users.FindByIdAsync(userId.ToString());
        if (user is null)
        {
            return Result.Failure("not_found", "User was not found.", ErrorKind.NotFound);
        }

        // Phase 9 — the same protections as a full edit.
        if (!isActive)
        {
            if (await CheckCanManageAsync(userId, ct) is AppError cannotManage)
            {
                return Result.Failure(cannotManage);
            }

            if (userId == _currentUser.RequireUserId())
            {
                return Result.Failure(SelfDeactivation());
            }

            if (await IsLastActiveAdministratorAsync(userId, ct))
            {
                return Result.Failure(LastAdministrator());
            }
        }

        user.IsActive = isActive;
        await _users.UpdateAsync(user);

        if (!isActive)
        {
            await RevokeRefreshTokensAsync(userId, ct);
        }

        return Result.Success();
    }

    public async Task<Result<IReadOnlyList<string>>> GetRoleNamesAsync(CancellationToken ct = default)
    {
        List<string> names = await _roles.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => r.Name!)
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<string>>(names);
    }

    // ------------------------------------------------------------------ Phase 9

    public async Task<Result<UserAdminDto>> UpdateAsync(
        Guid userId,
        UpdateUserRequest request,
        CancellationToken ct = default)
    {
        Guid caller = _currentUser.RequireUserId();

        ApplicationUser? user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return Result<UserAdminDto>.Failure(NotFound());
        }

        if (await CheckCanManageAsync(userId, ct) is AppError cannotManage)
        {
            return Result<UserAdminDto>.Failure(cannotManage);
        }

        // ---- roles: every name must exist, and there must be at least one.
        List<string> requested = request.Roles
            .Select(r => r.Trim())
            .Where(r => r.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        if (requested.Count == 0)
        {
            return Result<UserAdminDto>.Failure(Field("roles",
                "Give them at least one role. A person with no role can sign in and do nothing."));
        }

        List<Guid> wanted = await RoleIdsAsync(requested, ct);

        if (wanted.Count != requested.Count)
        {
            return Result<UserAdminDto>.Failure(Field("roles", "One or more of those roles no longer exist."));
        }

        List<Guid> current = await _db.UserRoles
            .Where(ur => ur.UserId == userId)
            .Select(ur => ur.RoleId)
            .ToListAsync(ct);

        List<Guid> added = wanted.Except(current).ToList();
        List<Guid> removed = current.Except(wanted).ToList();

        Guid adminRoleId = await AdministratorRoleIdAsync(ct);
        bool wasAdmin = current.Contains(adminRoleId);
        bool staysAdmin = wanted.Contains(adminRoleId) && request.IsActive;

        // ---- nobody locks themselves out.
        if (userId == caller)
        {
            if (!request.IsActive)
            {
                return Result<UserAdminDto>.Failure(SelfDeactivation());
            }

            if (wasAdmin && !wanted.Contains(adminRoleId))
            {
                return Result<UserAdminDto>.Failure(new AppError(
                    "self_demotion",
                    "You cannot take Administrator off yourself. Ask another administrator to do it.",
                    ErrorKind.Validation,
                    new Dictionary<string, string[]> { ["roles"] = ["You cannot remove your own Administrator role."] }));
            }
        }

        // ---- and nobody locks everybody out.
        if (wasAdmin && user.IsActive && !staysAdmin && await IsLastActiveAdministratorAsync(userId, ct))
        {
            return Result<UserAdminDto>.Failure(LastAdministrator());
        }

        if (await CheckGrantableAsync(added, ct) is AppError tooMuch)
        {
            return Result<UserAdminDto>.Failure(tooMuch);
        }

        // ---- email stays unique; Identity is configured to require it.
        string email = request.Email.Trim();
        string? normalizedEmail = _users.NormalizeEmail(email);

        bool emailTaken = await _db.Users
            .AnyAsync(u => u.NormalizedEmail == normalizedEmail && u.Id != userId, ct);

        if (emailTaken)
        {
            return Result<UserAdminDto>.Failure(new AppError(
                "duplicate_email",
                "Another user already has that email address.",
                ErrorKind.Conflict,
                new Dictionary<string, string[]> { ["email"] = ["Another user already has that email address."] }));
        }

        if (await CheckManagerAsync(userId, request.ManagerId, ct) is AppError badManager)
        {
            return Result<UserAdminDto>.Failure(badManager);
        }

        // ---- apply, in ONE save. Written straight through the context rather than
        // through UserManager, whose helpers each save separately: a failure half
        // way would leave somebody with their old roles removed and their new ones
        // missing. One SaveChanges is one transaction, and the retrying execution
        // strategy retries it whole.
        bool deactivating = user.IsActive && !request.IsActive;

        user.Email = email;
        user.NormalizedEmail = normalizedEmail;
        user.FullName = request.FullName.Trim();
        user.Department = Trim(request.Department);
        user.Designation = Trim(request.Designation);
        user.EmployeeCode = Trim(request.EmployeeCode);
        user.ManagerId = request.ManagerId;
        user.IsActive = request.IsActive;
        user.ConcurrencyStamp = Guid.NewGuid().ToString();

        if (removed.Count > 0)
        {
            List<IdentityUserRole<Guid>> gone = await _db.UserRoles
                .Where(ur => ur.UserId == userId && removed.Contains(ur.RoleId))
                .ToListAsync(ct);

            _db.UserRoles.RemoveRange(gone);
        }

        foreach (Guid roleId in added)
        {
            _db.UserRoles.Add(new IdentityUserRole<Guid> { UserId = userId, RoleId = roleId });
        }

        // Taking a permission away should not wait for their session to run out.
        // Their refresh tokens are retired, so the next token they get is issued
        // with the new set — which means signing in again.
        if (deactivating || removed.Count > 0)
        {
            DateTimeOffset now = _clock.UtcNow;

            List<RefreshToken> live = await _db.RefreshTokens
                .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
                .ToListAsync(ct);

            foreach (RefreshToken token in live)
            {
                token.RevokedAtUtc = now;
            }
        }

        await _db.SaveChangesAsync(ct);

        return await GetAsync(userId, ct);
    }

    public async Task<Result> ResetPasswordAsync(
        Guid userId,
        ResetPasswordRequest request,
        CancellationToken ct = default)
    {
        ApplicationUser? user = await _db.Users.FirstOrDefaultAsync(u => u.Id == userId, ct);

        if (user is null)
        {
            return Result.Failure(NotFound());
        }

        // Resetting somebody's password is taking over their account for as long as
        // it takes them to notice. Same rule as everywhere else on this screen.
        if (await CheckCanManageAsync(userId, ct) is AppError cannotManage)
        {
            return Result.Failure(cannotManage);
        }

        // Every configured password rule, checked BEFORE anything is changed. Doing
        // it as remove-then-add would leave the account with no password at all
        // when the new one turned out too short.
        List<string> problems = [];

        foreach (IPasswordValidator<ApplicationUser> validator in _users.PasswordValidators)
        {
            IdentityResult check = await validator.ValidateAsync(_users, user, request.NewPassword);

            if (!check.Succeeded)
            {
                problems.AddRange(check.Errors.Select(e => e.Description));
            }
        }

        if (problems.Count > 0)
        {
            return Result.Failure(new AppError(
                "weak_password",
                "That password does not meet the password rules.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { ["newPassword"] = problems.ToArray() }));
        }

        user.PasswordHash = _users.PasswordHasher.HashPassword(user, request.NewPassword);
        user.MustChangePassword = true;
        user.SecurityStamp = Guid.NewGuid().ToString("N");
        user.ConcurrencyStamp = Guid.NewGuid().ToString();

        // A reset is usually because they were locked out; start them clean.
        user.AccessFailedCount = 0;
        user.LockoutEnd = null;

        DateTimeOffset now = _clock.UtcNow;

        List<RefreshToken> live = await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ToListAsync(ct);

        foreach (RefreshToken token in live)
        {
            token.RevokedAtUtc = now;
        }

        await _db.SaveChangesAsync(ct);

        return Result.Success();
    }

    // ------------------------------------------------------------------ helpers

    private async Task<List<UserAdminDto>> ToDtosAsync(List<ApplicationUser> users, CancellationToken ct)
    {
        Guid[] ids = users.Select(u => u.Id).ToArray();

        // Roles for the whole page in one query, rather than one per user.
        var roleRows = await (
                from ur in _db.UserRoles
                join r in _db.Roles on ur.RoleId equals r.Id
                where ids.Contains(ur.UserId)
                select new { ur.UserId, r.Name })
            .ToListAsync(ct);

        Guid[] managerIds = users
            .Where(u => u.ManagerId.HasValue)
            .Select(u => u.ManagerId!.Value)
            .Distinct()
            .ToArray();

        Dictionary<Guid, string> managers = await _db.Users
            .AsNoTracking()
            .Where(u => managerIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);

        Guid? caller = _currentUser.UserId;

        return users.Select(user => new UserAdminDto
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email ?? string.Empty,
            FullName = user.FullName,
            Department = user.Department,
            Designation = user.Designation,
            EmployeeCode = user.EmployeeCode,
            ManagerId = user.ManagerId,
            ManagerName = user.ManagerId is Guid manager ? managers.GetValueOrDefault(manager) : null,
            IsActive = user.IsActive,
            MustChangePassword = user.MustChangePassword,
            Roles = roleRows
                .Where(row => row.UserId == user.Id && row.Name != null)
                .Select(row => row.Name!)
                .OrderBy(name => name, StringComparer.OrdinalIgnoreCase)
                .ToList(),
            CreatedAtUtc = user.CreatedAtUtc,
            LastLoginAtUtc = user.LastLoginAtUtc,
            IsCurrentUser = caller == user.Id
        }).ToList();
    }

    private async Task<List<Guid>> RoleIdsAsync(IEnumerable<string> names, CancellationToken ct)
    {
        List<string> normalized = names
            .Select(name => _roles.NormalizeKey(name) ?? string.Empty)
            .Where(name => name.Length > 0)
            .ToList();

        return await _db.Roles
            .Where(r => r.NormalizedName != null && normalized.Contains(r.NormalizedName))
            .Select(r => r.Id)
            .ToListAsync(ct);
    }

    private async Task<Guid> AdministratorRoleIdAsync(CancellationToken ct)
    {
        string? normalized = _roles.NormalizeKey(AppRoles.Administrator);

        return await _db.Roles
            .Where(r => r.NormalizedName == normalized)
            .Select(r => r.Id)
            .FirstOrDefaultAsync(ct);
    }

    /// <summary>
    /// Whether taking Administrator (or activity) away from this person would leave
    /// nobody who can administer the system.
    /// </summary>
    private async Task<bool> IsLastActiveAdministratorAsync(Guid userId, CancellationToken ct)
    {
        Guid adminRoleId = await AdministratorRoleIdAsync(ct);

        bool isAdmin = await _db.UserRoles.AnyAsync(ur => ur.UserId == userId && ur.RoleId == adminRoleId, ct);

        if (!isAdmin)
        {
            return false;
        }

        int others = await (
                from ur in _db.UserRoles
                join u in _db.Users on ur.UserId equals u.Id
                where ur.RoleId == adminRoleId && u.IsActive && u.Id != userId
                select u.Id)
            .CountAsync(ct);

        return others == 0;
    }

    /// <summary>
    /// Nobody can hand out a permission they do not hold — here, by assigning a role
    /// that carries one. Without this, anyone allowed to manage users could give
    /// themselves Administrator.
    /// </summary>
    private async Task<AppError?> CheckGrantableAsync(IReadOnlyCollection<Guid> roleIds, CancellationToken ct)
    {
        if (roleIds.Count == 0)
        {
            return null;
        }

        List<string> granted = await _db.RoleClaims
            .AsNoTracking()
            .Where(c => roleIds.Contains(c.RoleId) && c.ClaimType == Permissions.ClaimType && c.ClaimValue != null)
            .Select(c => c.ClaimValue!)
            .Distinct()
            .ToListAsync(ct);

        List<string> missing = granted.Where(p => !_currentUser.HasPermission(p)).OrderBy(p => p).ToList();

        return missing.Count == 0
            ? null
            : new AppError(
                "cannot_grant",
                $"You can only give someone a role whose permissions you hold yourself. You do not hold: {string.Join(", ", missing)}.",
                ErrorKind.Forbidden,
                new Dictionary<string, string[]> { ["roles"] = [$"Includes permissions you do not hold: {string.Join(", ", missing)}."] });
    }

    /// <summary>
    /// The same rule the other way round: you can only manage somebody whose
    /// permissions you hold yourself. Otherwise a user manager could reset the
    /// Administrator's password and sign in as them.
    /// </summary>
    private async Task<AppError?> CheckCanManageAsync(Guid targetUserId, CancellationToken ct)
    {
        List<string> theirs = await (
                from ur in _db.UserRoles
                join c in _db.RoleClaims on ur.RoleId equals c.RoleId
                where ur.UserId == targetUserId && c.ClaimType == Permissions.ClaimType && c.ClaimValue != null
                select c.ClaimValue!)
            .Distinct()
            .ToListAsync(ct);

        List<string> missing = theirs.Where(p => !_currentUser.HasPermission(p)).OrderBy(p => p).ToList();

        return missing.Count == 0
            ? null
            : new AppError(
                "cannot_manage",
                $"This person holds permissions you do not ({string.Join(", ", missing)}), so you cannot change their account.",
                ErrorKind.Forbidden);
    }

    /// <summary>
    /// A reporting manager must be a real, active person, not the user themselves,
    /// and must not create a loop — A reports to B reports to A would send a
    /// "reporting manager" approval round in a circle.
    /// </summary>
    private async Task<AppError?> CheckManagerAsync(Guid userId, Guid? managerId, CancellationToken ct)
    {
        if (managerId is not Guid manager)
        {
            return null;
        }

        if (manager == userId)
        {
            return Field("managerId", "A person cannot be their own reporting manager.");
        }

        var target = await _db.Users
            .AsNoTracking()
            .Where(u => u.Id == manager)
            .Select(u => new { u.IsActive, u.ManagerId, u.FullName })
            .FirstOrDefaultAsync(ct);

        if (target is null || !target.IsActive)
        {
            return Field("managerId", "That reporting manager was not found, or is not active.");
        }

        // Walk up the chain from the proposed manager. Reaching this user again
        // means a loop. Bounded, in case the data already contains one.
        Guid? cursor = target.ManagerId;

        for (int hops = 0; cursor is Guid next && hops < 50; hops++)
        {
            if (next == userId)
            {
                return Field("managerId",
                    $"That would make a loop: {target.FullName} already reports, directly or through others, to this person.");
            }

            cursor = await _db.Users
                .AsNoTracking()
                .Where(u => u.Id == next)
                .Select(u => u.ManagerId)
                .FirstOrDefaultAsync(ct);
        }

        return null;
    }

    private async Task RevokeRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        DateTimeOffset now = _clock.UtcNow;

        await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), ct);
    }

    private static AppError NotFound()
        => new("not_found", "User was not found.", ErrorKind.NotFound);

    private static AppError SelfDeactivation()
        => new("self_deactivation",
            "You cannot deactivate your own account.",
            ErrorKind.Validation,
            new Dictionary<string, string[]> { ["isActive"] = ["You cannot deactivate your own account."] });

    private static AppError LastAdministrator()
        => new("last_administrator",
            "This is the last active administrator. Make somebody else an administrator first.",
            ErrorKind.Conflict);

    private static AppError Field(string field, string message)
        => new("invalid_user", message, ErrorKind.Validation,
            new Dictionary<string, string[]> { [field] = [message] });

    private static string? Trim(string? value)
        => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    // ------------------------------------------------------- Phase 10: lookups

    /// <summary>Enough for a long list of plant staff; a User field is not a directory.</summary>
    private const int PeopleLookupLimit = 2000;

    public async Task<Result<IReadOnlyList<PersonOptionDto>>> LookupPeopleAsync(
        Guid? roleId,
        IReadOnlyCollection<Guid> include,
        CancellationToken ct = default)
    {
        IQueryable<ApplicationUser> active = _db.Users.AsNoTracking().Where(u => u.IsActive);

        if (roleId is Guid role)
        {
            active = active.Where(u => _db.UserRoles.Any(ur => ur.UserId == u.Id && ur.RoleId == role));
        }

        List<PersonOptionDto> people = await active
            .OrderBy(u => u.FullName)
            .Take(PeopleLookupLimit)
            .Select(u => new PersonOptionDto
            {
                Id = u.Id,
                FullName = u.FullName,
                UserName = u.UserName ?? string.Empty,
                Department = u.Department,
                Designation = u.Designation,
                IsActive = u.IsActive
            })
            .ToListAsync(ct);

        Guid[] missing = include.Where(id => people.All(p => p.Id != id)).Distinct().ToArray();

        if (missing.Length > 0)
        {
            people.AddRange(await _db.Users
                .AsNoTracking()
                .Where(u => missing.Contains(u.Id))
                .Select(u => new PersonOptionDto
                {
                    Id = u.Id,
                    FullName = u.FullName,
                    UserName = u.UserName ?? string.Empty,
                    Department = u.Department,
                    Designation = u.Designation,
                    IsActive = u.IsActive
                })
                .ToListAsync(ct));
        }

        return Result.Success<IReadOnlyList<PersonOptionDto>>(people);
    }

    public async Task<Result<IReadOnlyList<RoleOptionDto>>> LookupRolesAsync(CancellationToken ct = default)
    {
        List<RoleOptionDto> roles = await _db.Roles
            .AsNoTracking()
            .OrderBy(r => r.Name)
            .Select(r => new RoleOptionDto { Id = r.Id, Name = r.Name ?? string.Empty })
            .ToListAsync(ct);

        return Result.Success<IReadOnlyList<RoleOptionDto>>(roles);
    }
}
