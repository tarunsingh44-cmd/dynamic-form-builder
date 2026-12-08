using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Tokens;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Application.Auth;
using MySetu.FormEngine.Application.Configuration;
using MySetu.FormEngine.Application.Security;
using MySetu.FormEngine.Application.Submissions;
using MySetu.FormEngine.Application.Workflow;
using MySetu.FormEngine.Infrastructure.Configuration;
using MySetu.FormEngine.Infrastructure.Identity;
using MySetu.FormEngine.Infrastructure.Persistence;
using MySetu.FormEngine.Infrastructure.Persistence.Interceptors;
using MySetu.FormEngine.Infrastructure.Seed;
using MySetu.FormEngine.Infrastructure.Services;
using MySetu.FormEngine.Infrastructure.Submissions;
using MySetu.FormEngine.Infrastructure.Workflow;

namespace MySetu.FormEngine.Infrastructure;

/// <summary>
/// One registration entry point for the whole infrastructure layer. Program.cs calls
/// this and stays readable; later phases add their services here, not in Program.cs.
/// </summary>
public static class DependencyInjection
{
    public static IServiceCollection AddInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<JwtOptions>()
            .Bind(configuration.GetSection(JwtOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        services.AddOptions<SeedOptions>()
            .Bind(configuration.GetSection(SeedOptions.SectionName));

        services.AddHttpContextAccessor();
        services.AddScoped<ICurrentUser, CurrentUser>();
        services.AddSingleton<IDateTimeProvider, SystemDateTimeProvider>();

        services.AddScoped<AuditingSaveChangesInterceptor>();

        string connectionString = configuration.GetConnectionString("Default")
            ?? throw new InvalidOperationException(
                "Connection string 'Default' is missing. Set ConnectionStrings:Default.");

        // Phase 12A — the database is a setting ("Database:Provider"), PostgreSQL when
        // absent. Read once here so a wrong value stops the API at startup.
        string provider = DatabaseProviders.Normalise(configuration[DatabaseProviders.ConfigurationKey]);

        services.AddDbContext<AppDbContext>((serviceProvider, options) =>
        {
            if (provider == DatabaseProviders.SqlServer)
            {
                // SQL Server's migrations are generated into their own project, because
                // migrations are written in one database's SQL and cannot be shared.
                options.UseSqlServer(connectionString, sql =>
                {
                    sql.MigrationsAssembly(DatabaseProviders.SqlServerMigrationsAssembly);
                    sql.MigrationsHistoryTable(DatabaseProviders.MigrationsHistoryTable);
                    sql.EnableRetryOnFailure(3);
                });
            }
            else if (provider == DatabaseProviders.Oracle)
            {
                // Phase 12D — Oracle, with its own migrations project like SQL Server.
                options.UseOracle(connectionString, oracle =>
                {
                    oracle.MigrationsAssembly(DatabaseProviders.OracleMigrationsAssembly);
                    oracle.MigrationsHistoryTable(DatabaseProviders.MigrationsHistoryTable);
                    OracleCompatibility.UseDatabaseVersion19(oracle);
                });

                // Oracle stores '' as NULL; this puts "" back on load (see OracleConventions).
                options.AddInterceptors(OracleEmptyTextInterceptor.Instance);
            }
            else
            {
                options.UseNpgsql(connectionString, npgsql =>
                {
                    npgsql.MigrationsHistoryTable("__ef_migrations_history");
                    npgsql.EnableRetryOnFailure(3);
                });
            }

            // The model differs slightly per provider, so it is cached per provider.
            options.ReplaceService<
                Microsoft.EntityFrameworkCore.Infrastructure.IModelCacheKeyFactory,
                ProviderAwareModelCacheKeyFactory>();

            options.AddInterceptors(serviceProvider.GetRequiredService<AuditingSaveChangesInterceptor>());
        });

        services.AddIdentityCore<ApplicationUser>(options =>
            {
                options.User.RequireUniqueEmail = true;

                options.Password.RequiredLength = 8;
                options.Password.RequireDigit = true;
                options.Password.RequireUppercase = true;
                options.Password.RequireLowercase = true;
                options.Password.RequireNonAlphanumeric = false;

                options.Lockout.MaxFailedAccessAttempts = 5;
                options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
            })
            .AddRoles<ApplicationRole>()
            .AddEntityFrameworkStores<AppDbContext>()
            .AddDefaultTokenProviders();

        services.AddScoped<ITokenService, JwtTokenService>();
        services.AddScoped<IAuthService, AuthService>();
        services.AddScoped<IUserAdminService, UserAdminService>();
        services.AddScoped<IRoleAdminService, RoleAdminService>();
        services.AddScoped<DbSeeder>();

        // Phase 2 — configuration services. Generic: one implementation serves every
        // module, form and master list an admin will ever create.
        services.AddScoped<IModuleService, ModuleService>();
        services.AddScoped<IFormDefinitionService, FormDefinitionService>();
        services.AddScoped<IMasterDataService, MasterDataService>();

        // Phase 3 — the definition contract behind the dynamic renderer.
        services.AddScoped<IFormStructureService, FormStructureService>();

        // Phase 7 — runtime. One service for every submission of every form.
        services.AddOptions<AttachmentOptions>()
            .Bind(configuration.GetSection(AttachmentOptions.SectionName));

        // Local disk today. Swapping in Azure Blob is this one line — storage keys
        // are opaque strings so that nothing above this cares which it is.
        services.AddSingleton<IFileStore, LocalFileStore>();
        services.AddScoped<ISubmissionService, SubmissionService>();

        // Phase 8 — approval routes and the tasks they produce. Generic: one pair
        // of services for every form an admin will ever configure.
        services.AddScoped<IWorkflowService, WorkflowService>();
        services.AddScoped<IApprovalService, ApprovalService>();

        // Phase 10 — the home page's statistics.
        services.AddScoped<Application.Dashboard.IDashboardService, Dashboard.DashboardService>();

        return services;
    }

    /// <summary>
    /// JWT bearer validation plus one authorization policy per permission.
    /// Controllers then say [Authorize(Permissions.FormWrite)] and the check is
    /// enforced server-side; whatever Angular believes about the user is irrelevant.
    /// </summary>
    public static IServiceCollection AddApiSecurity(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        JwtOptions jwt = configuration.GetSection(JwtOptions.SectionName).Get<JwtOptions>()
            ?? throw new InvalidOperationException("Jwt configuration section is missing.");

        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                // No inbound mapping: claims arrive with the exact short names the
                // token was written with, matching JwtClaimNames on both sides.
                options.MapInboundClaims = false;
                options.RequireHttpsMetadata = false;
                options.SaveToken = false;

                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuer = true,
                    ValidIssuer = jwt.Issuer,
                    ValidateAudience = true,
                    ValidAudience = jwt.Audience,
                    ValidateIssuerSigningKey = true,
                    IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwt.SigningKey)),
                    ValidateLifetime = true,
                    ClockSkew = TimeSpan.FromSeconds(jwt.ClockSkewSeconds),

                    // Must match what JwtTokenService issues, or IsInRole and
                    // [Authorize(Roles = ...)] silently never match.
                    RoleClaimType = JwtClaimNames.Role,
                    NameClaimType = JwtClaimNames.Name
                };
            });

        services.AddAuthorization(options =>
        {
            foreach (string permission in Permissions.All)
            {
                options.AddPolicy(permission, policy => policy
                    .RequireAuthenticatedUser()
                    .RequireClaim(Permissions.ClaimType, permission));
            }
        });

        return services;
    }
}
