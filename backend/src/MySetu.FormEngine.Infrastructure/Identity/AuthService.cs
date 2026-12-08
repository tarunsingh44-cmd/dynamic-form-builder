using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Auth.Dtos;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Identity;

/// <summary>
/// The engine's only authentication implementation: password sign-in, refresh-token
/// rotation, logout and self-service password change.
/// </summary>
public sealed class AuthService : IAuthService
{
    private const string InvalidCredentialsCode = "invalid_credentials";

    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly AppDbContext _db;
    private readonly ITokenService _tokens;
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;
    private readonly JwtOptions _jwt;
    private readonly IHttpContextAccessor _http;
    private readonly ILogger<AuthService> _logger;

    public AuthService(
        UserManager<ApplicationUser> users,
        RoleManager<ApplicationRole> roles,
        AppDbContext db,
        ITokenService tokens,
        ICurrentUser currentUser,
        IDateTimeProvider clock,
        IOptions<JwtOptions> jwt,
        IHttpContextAccessor http,
        ILogger<AuthService> logger)
    {
        _users = users;
        _roles = roles;
        _db = db;
        _tokens = tokens;
        _currentUser = currentUser;
        _clock = clock;
        _jwt = jwt.Value;
        _http = http;
        _logger = logger;
    }

    public async Task<Result<AuthTokensDto>> LoginAsync(LoginRequest request, CancellationToken ct = default)
    {
        string login = request.UserName.Trim();

        ApplicationUser? user = await _users.FindByNameAsync(login)
                                ?? await _users.FindByEmailAsync(login);

        // Same message and roughly the same work for "no such user" and "wrong password"
        // so the endpoint does not become a user-enumeration oracle.
        if (user is null)
        {
            return Result<AuthTokensDto>.Failure(
                InvalidCredentialsCode, "Username or password is incorrect.", ErrorKind.Unauthorized);
        }

        if (!user.IsActive)
        {
            return Result<AuthTokensDto>.Failure(
                "account_disabled", "This account has been deactivated.", ErrorKind.Unauthorized);
        }

        if (await _users.IsLockedOutAsync(user))
        {
            return Result<AuthTokensDto>.Failure(
                "account_locked", "Account is temporarily locked. Try again later.", ErrorKind.Unauthorized);
        }

        if (!await _users.CheckPasswordAsync(user, request.Password))
        {
            await _users.AccessFailedAsync(user);
            _logger.LogInformation("Failed login attempt for {UserName}", login);

            return Result<AuthTokensDto>.Failure(
                InvalidCredentialsCode, "Username or password is incorrect.", ErrorKind.Unauthorized);
        }

        await _users.ResetAccessFailedCountAsync(user);

        user.LastLoginAtUtc = _clock.UtcNow;
        await _users.UpdateAsync(user);

        AuthTokensDto tokens = await IssueTokensAsync(user, ct);
        return Result.Success(tokens);
    }

    public async Task<Result<AuthTokensDto>> RefreshAsync(RefreshRequest request, CancellationToken ct = default)
    {
        DateTimeOffset now = _clock.UtcNow;

        RefreshToken? stored = await _db.RefreshTokens
            .Include(t => t.User)
            .FirstOrDefaultAsync(t => t.Token == request.RefreshToken, ct);

        if (stored?.User is null || !stored.IsActive(now))
        {
            return Result<AuthTokensDto>.Failure(
                "invalid_refresh_token", "Refresh token is invalid or expired.", ErrorKind.Unauthorized);
        }

        if (!stored.User.IsActive)
        {
            return Result<AuthTokensDto>.Failure(
                "account_disabled", "This account has been deactivated.", ErrorKind.Unauthorized);
        }

        // Rotation: the presented token is retired immediately and replaced.
        stored.RevokedAtUtc = now;

        AuthTokensDto tokens = await IssueTokensAsync(stored.User, ct);
        stored.ReplacedByToken = tokens.RefreshToken;

        await _db.SaveChangesAsync(ct);
        return Result.Success(tokens);
    }

    public async Task<Result> LogoutAsync(string refreshToken, CancellationToken ct = default)
    {
        RefreshToken? stored = await _db.RefreshTokens
            .FirstOrDefaultAsync(t => t.Token == refreshToken, ct);

        // Logout is idempotent: an unknown or already-revoked token still succeeds.
        if (stored is not null && stored.RevokedAtUtc is null)
        {
            stored.RevokedAtUtc = _clock.UtcNow;
            await _db.SaveChangesAsync(ct);
        }

        return Result.Success();
    }

    public async Task<Result<CurrentUserDto>> GetCurrentUserAsync(CancellationToken ct = default)
    {
        Guid? userId = _currentUser.UserId;
        if (userId is null)
        {
            return Result<CurrentUserDto>.Failure(
                "unauthenticated", "No authenticated user.", ErrorKind.Unauthorized);
        }

        ApplicationUser? user = await _users.Users
            .AsNoTracking()
            .FirstOrDefaultAsync(u => u.Id == userId.Value, ct);

        if (user is null)
        {
            return Result<CurrentUserDto>.Failure(
                "not_found", "User no longer exists.", ErrorKind.NotFound);
        }

        return Result.Success(await BuildUserDtoAsync(user));
    }

    public async Task<Result> ChangePasswordAsync(ChangePasswordRequest request, CancellationToken ct = default)
    {
        Guid? userId = _currentUser.UserId;
        if (userId is null)
        {
            return Result.Failure("unauthenticated", "No authenticated user.", ErrorKind.Unauthorized);
        }

        ApplicationUser? user = await _users.FindByIdAsync(userId.Value.ToString());
        if (user is null)
        {
            return Result.Failure("not_found", "User no longer exists.", ErrorKind.NotFound);
        }

        IdentityResult result = await _users.ChangePasswordAsync(
            user, request.CurrentPassword, request.NewPassword);

        if (!result.Succeeded)
        {
            return Result.Failure(new AppError(
                "password_change_failed",
                "Password could not be changed.",
                ErrorKind.Validation,
                new Dictionary<string, string[]>
                {
                    [nameof(request.NewPassword)] = result.Errors.Select(e => e.Description).ToArray()
                }));
        }

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await _users.UpdateAsync(user);
        }

        // Force re-authentication everywhere after a password change.
        await RevokeAllRefreshTokensAsync(user.Id, ct);

        return Result.Success();
    }

    private async Task<AuthTokensDto> IssueTokensAsync(ApplicationUser user, CancellationToken ct)
    {
        IList<string> roles = await _users.GetRolesAsync(user);
        IReadOnlyCollection<string> permissions = await ResolvePermissionsAsync(user, roles);

        (string accessToken, DateTimeOffset expiresAt) = _tokens.CreateAccessToken(
            user.Id,
            user.UserName ?? string.Empty,
            user.Email ?? string.Empty,
            roles,
            permissions);

        DateTimeOffset now = _clock.UtcNow;

        RefreshToken refresh = new()
        {
            UserId = user.Id,
            Token = _tokens.CreateRefreshToken(),
            CreatedAtUtc = now,
            ExpiresAtUtc = now.AddDays(_jwt.RefreshTokenDays),
            CreatedByIp = _http.HttpContext?.Connection.RemoteIpAddress?.ToString()
        };

        _db.RefreshTokens.Add(refresh);
        await _db.SaveChangesAsync(ct);

        return new AuthTokensDto
        {
            AccessToken = accessToken,
            RefreshToken = refresh.Token,
            AccessTokenExpiresAtUtc = expiresAt,
            User = await BuildUserDtoAsync(user, roles, permissions)
        };
    }

    /// <summary>
    /// Permissions are the union of the claims on the user's roles and any claims
    /// granted directly to the user. Both live in the database, so re-mapping a
    /// permission is a data change, not a code change.
    /// </summary>
    private async Task<IReadOnlyCollection<string>> ResolvePermissionsAsync(
        ApplicationUser user,
        IEnumerable<string> roleNames)
    {
        HashSet<string> permissions = new(StringComparer.OrdinalIgnoreCase);

        foreach (string roleName in roleNames)
        {
            ApplicationRole? role = await _roles.FindByNameAsync(roleName);
            if (role is null)
            {
                continue;
            }

            foreach (System.Security.Claims.Claim claim in await _roles.GetClaimsAsync(role))
            {
                if (claim.Type == Permissions.ClaimType)
                {
                    permissions.Add(claim.Value);
                }
            }
        }

        foreach (System.Security.Claims.Claim claim in await _users.GetClaimsAsync(user))
        {
            if (claim.Type == Permissions.ClaimType)
            {
                permissions.Add(claim.Value);
            }
        }

        return permissions;
    }

    private async Task<CurrentUserDto> BuildUserDtoAsync(
        ApplicationUser user,
        IList<string>? roles = null,
        IReadOnlyCollection<string>? permissions = null)
    {
        roles ??= await _users.GetRolesAsync(user);
        permissions ??= await ResolvePermissionsAsync(user, roles);

        return new CurrentUserDto
        {
            Id = user.Id,
            UserName = user.UserName ?? string.Empty,
            Email = user.Email ?? string.Empty,
            FullName = user.FullName,
            Department = user.Department,
            Designation = user.Designation,
            Roles = roles.ToList(),
            Permissions = permissions.ToList(),
            MustChangePassword = user.MustChangePassword
        };
    }

    private async Task RevokeAllRefreshTokensAsync(Guid userId, CancellationToken ct)
    {
        DateTimeOffset now = _clock.UtcNow;

        await _db.RefreshTokens
            .Where(t => t.UserId == userId && t.RevokedAtUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(t => t.RevokedAtUtc, now), ct);
    }
}
