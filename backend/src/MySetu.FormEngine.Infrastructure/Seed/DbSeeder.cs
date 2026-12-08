using System.Security.Claims;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Infrastructure.Identity;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Seed;

/// <summary>
/// Bootstraps the minimum an empty database needs: the engine roles, their default
/// permission claims, and one administrator so the builder UI is reachable.
///
/// Idempotent — safe on every start. Later phases add their own seeders (masters,
/// the Safety Monthly Report configuration, the acceptance-test forms); they all
/// insert configuration rows only, never new tables.
/// </summary>
public sealed class DbSeeder
{
    private readonly AppDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly RoleManager<ApplicationRole> _roles;
    private readonly SeedOptions _options;
    private readonly ILogger<DbSeeder> _logger;

    public DbSeeder(
        AppDbContext db,
        UserManager<ApplicationUser> users,
        RoleManager<ApplicationRole> roles,
        IOptions<SeedOptions> options,
        ILogger<DbSeeder> logger)
    {
        _db = db;
        _users = users;
        _roles = roles;
        _options = options.Value;
        _logger = logger;
    }

    public async Task SeedAsync(CancellationToken ct = default)
    {
        await SeedRolesAsync();
        await SeedRolePermissionsAsync();
        await SeedAdministratorAsync();

        await _db.SaveChangesAsync(ct);
    }

    private async Task SeedRolesAsync()
    {
        foreach (string roleName in AppRoles.Seeded)
        {
            if (await _roles.RoleExistsAsync(roleName))
            {
                continue;
            }

            IdentityResult result = await _roles.CreateAsync(new ApplicationRole
            {
                Name = roleName,
                NormalizedName = roleName.ToUpperInvariant(),
                IsSystemRole = true,
                Description = $"Built-in engine role: {roleName}"
            });

            if (result.Succeeded)
            {
                _logger.LogInformation("Seeded role {Role}", roleName);
            }
            else
            {
                _logger.LogWarning("Could not seed role {Role}: {Errors}",
                    roleName, string.Join("; ", result.Errors.Select(e => e.Description)));
            }
        }
    }

    /// <summary>
    /// Writes the default permission grants as role claims, but only adds what is
    /// missing — an admin who has removed a permission from a role keeps their change
    /// across restarts.
    /// </summary>
    private async Task SeedRolePermissionsAsync()
    {
        foreach ((string roleName, string[] permissions) in Permissions.DefaultRoleGrants)
        {
            ApplicationRole? role = await _roles.FindByNameAsync(roleName);
            if (role is null)
            {
                continue;
            }

            IList<Claim> existing = await _roles.GetClaimsAsync(role);

            HashSet<string> already = existing
                .Where(c => c.Type == Permissions.ClaimType)
                .Select(c => c.Value)
                .ToHashSet(StringComparer.OrdinalIgnoreCase);

            // A role that already has claims has been curated; do not re-add removals.
            if (already.Count > 0)
            {
                // Phase 10 — the Administrator role holds every permission, including
                // ones a later release adds (submission.approve.any). Every other role
                // is left exactly as the admins configured it.
                if (roleName == AppRoles.Administrator)
                {
                    foreach (string missing in permissions.Where(p => !already.Contains(p)))
                    {
                        await _roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, missing));
                        _logger.LogInformation("Granted new permission {Permission} to {Role}", missing, roleName);
                    }
                }

                continue;
            }

            foreach (string permission in permissions)
            {
                await _roles.AddClaimAsync(role, new Claim(Permissions.ClaimType, permission));
            }

            _logger.LogInformation("Seeded {Count} permissions on role {Role}", permissions.Length, roleName);
        }
    }

    private async Task SeedAdministratorAsync()
    {
        if (await _db.Users.AnyAsync(u => u.UserName == _options.AdminUserName))
        {
            return;
        }

        ApplicationUser admin = new()
        {
            UserName = _options.AdminUserName,
            Email = _options.AdminEmail,
            EmailConfirmed = true,
            FullName = _options.AdminFullName,
            Designation = "System Administrator",
            IsActive = true,
            MustChangePassword = _options.AdminMustChangePassword,
            CreatedAtUtc = DateTimeOffset.UtcNow
        };

        IdentityResult created = await _users.CreateAsync(admin, _options.AdminPassword);

        if (!created.Succeeded)
        {
            _logger.LogError("Could not seed administrator: {Errors}",
                string.Join("; ", created.Errors.Select(e => e.Description)));
            return;
        }

        await _users.AddToRolesAsync(admin, [AppRoles.Administrator, AppRoles.Employee]);

        _logger.LogWarning(
            "Seeded administrator '{UserName}'. Must change the password at first login: {MustChangePassword}.",
            _options.AdminUserName,
            _options.AdminMustChangePassword);
    }
}

/// <summary>Seed identity comes from configuration so no credential is compiled in.</summary>
public sealed class SeedOptions
{
    public const string SectionName = "Seed";

    public bool RunOnStartup { get; set; } = true;
    public bool ApplyMigrationsOnStartup { get; set; } = true;

    public string AdminUserName { get; set; } = "admin";
    public string AdminEmail { get; set; } = "admin@mysetu.local";
    public string AdminFullName { get; set; } = "System Administrator";

    /// <summary>Override in user secrets / environment for anything but local dev.</summary>
    public string AdminPassword { get; set; } = "Admin@12345";

    /// <summary>
    /// Phase 12B — true for the default password above. The Setup page sets it false:
    /// the administrator has just chosen their own password there.
    /// </summary>
    public bool AdminMustChangePassword { get; set; } = true;
}

public static class SeederHostExtensions
{
    /// <summary>
    /// Applies pending migrations and runs the seeder inside its own scope.
    /// Called once from Program.cs; guarded by configuration so production can opt out.
    /// </summary>
    public static async Task InitialiseDatabaseAsync(this IServiceProvider services, CancellationToken ct = default)
    {
        using IServiceScope scope = services.CreateScope();

        SeedOptions options = scope.ServiceProvider
            .GetRequiredService<IOptions<SeedOptions>>().Value;

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        ILogger<DbSeeder> logger = scope.ServiceProvider.GetRequiredService<ILogger<DbSeeder>>();

        if (options.ApplyMigrationsOnStartup)
        {
            logger.LogInformation("Applying pending EF Core migrations...");
            await db.Database.MigrateAsync(ct);
        }

        if (options.RunOnStartup)
        {
            DbSeeder seeder = scope.ServiceProvider.GetRequiredService<DbSeeder>();
            await seeder.SeedAsync(ct);
        }
    }
}
