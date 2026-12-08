using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using MySetu.FormEngine.Infrastructure.Identity;
using MySetu.FormEngine.Infrastructure.Persistence;
using MySetu.FormEngine.Infrastructure.Seed;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>The first administrator the Setup page creates.</summary>
public sealed record SetupAdministrator(string UserName, string Email, string FullName, string Password);

/// <summary>The outcome of one install step, in words for the Setup page.</summary>
public sealed record InstallStepOutcome(bool Succeeded, string Detail);

public interface IDatabaseInstaller
{
    /// <summary>The administrator password against the API's own Identity rules. Empty when it passes.</summary>
    Task<IReadOnlyList<string>> CheckPasswordAsync(string providerCode, string connectionString, SetupAdministrator administrator, CancellationToken ct);

    /// <summary>Creates the database if needed and applies every pending migration, one at a time.</summary>
    Task<InstallStepOutcome> MigrateAsync(string providerCode, string connectionString, Action<string> progress, CancellationToken ct);

    /// <summary>Roles, permissions and the administrator — the same seeder the API runs at startup.</summary>
    Task<InstallStepOutcome> SeedAsync(string providerCode, string connectionString, SetupAdministrator administrator, CancellationToken ct);
}

/// <summary>
/// Phase 12B — installs the engine on the database chosen on the Setup page.
///
/// It does not have its own copy of anything. Each step builds the API's real
/// Infrastructure registrations (AddInfrastructure) against the chosen provider and
/// connection string, so the migrations, model conventions, Identity rules and seeder
/// are exactly the ones the API uses once it restarts.
/// </summary>
public sealed class DatabaseInstaller : IDatabaseInstaller
{
    private readonly IConfiguration _hostConfiguration;
    private readonly ILoggerFactory _hostLoggers;

    public DatabaseInstaller(IConfiguration hostConfiguration, ILoggerFactory hostLoggers)
    {
        _hostConfiguration = hostConfiguration;
        _hostLoggers = hostLoggers;
    }

    public async Task<IReadOnlyList<string>> CheckPasswordAsync(
        string providerCode, string connectionString, SetupAdministrator administrator, CancellationToken ct)
    {
        await using ServiceProvider services = BuildServices(providerCode, connectionString, administrator, out _);
        await using AsyncServiceScope scope = services.CreateAsyncScope();

        // Validators only — nothing here touches the database.
        UserManager<ApplicationUser> users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        ApplicationUser candidate = new() { UserName = administrator.UserName, Email = administrator.Email };

        List<string> errors = [];

        foreach (IPasswordValidator<ApplicationUser> validator in users.PasswordValidators)
        {
            IdentityResult result = await validator.ValidateAsync(users, candidate, administrator.Password);
            errors.AddRange(result.Errors.Select(e => e.Description));
        }

        return errors;
    }

    public async Task<InstallStepOutcome> MigrateAsync(
        string providerCode, string connectionString, Action<string> progress, CancellationToken ct)
    {
        await using ServiceProvider services = BuildServices(providerCode, connectionString, null, out _);
        await using AsyncServiceScope scope = services.CreateAsyncScope();

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        if (!db.Database.GetMigrations().Any())
        {
            // SQL Server's and (Phase 12D) Oracle's migrations live in their own projects,
            // named after the provider: MySetu.FormEngine.Migrations.SqlServer / .Oracle.
            return new InstallStepOutcome(false, providerCode == DatabaseProviders.PostgreSql
                ? "There are no PostgreSQL migrations in this build."
                : $"There are no {providerCode} migrations in this build. Create them once on the development machine " +
                  $"(dotnet ef migrations add InitialCreate --project src/MySetu.FormEngine.Migrations.{providerCode} " +
                  $"--startup-project src/MySetu.FormEngine.Api -- --Database:Provider={providerCode}), then publish the API again.");
        }

        List<string> pending = (await db.Database.GetPendingMigrationsAsync(ct)).ToList();

        if (pending.Count == 0)
        {
            return new InstallStepOutcome(true, "The database is already up to date.");
        }

        IMigrator migrator = db.GetService<IMigrator>();

        for (int i = 0; i < pending.Count; i++)
        {
            progress($"Applying {i + 1} of {pending.Count}: {pending[i]}");

            // The first one also creates the database when it does not exist.
            await migrator.MigrateAsync(pending[i], ct);
        }

        return new InstallStepOutcome(true, $"Applied {pending.Count} migration(s); the last is {pending[^1]}.");
    }

    public async Task<InstallStepOutcome> SeedAsync(
        string providerCode, string connectionString, SetupAdministrator administrator, CancellationToken ct)
    {
        await using ServiceProvider services = BuildServices(providerCode, connectionString, administrator, out CapturingLoggerProvider captured);
        await using AsyncServiceScope scope = services.CreateAsyncScope();

        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        bool existed = await db.Users.AnyAsync(u => u.UserName == administrator.UserName, ct);

        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync(ct);

        if (existed)
        {
            return new InstallStepOutcome(true,
                $"Roles and permissions are in place. '{administrator.UserName}' already existed and was kept as it is (its password did not change).");
        }

        bool created = await db.Users.AnyAsync(u => u.UserName == administrator.UserName, ct);

        return created
            ? new InstallStepOutcome(true, $"Roles and permissions are in place, and administrator '{administrator.UserName}' was created.")
            : new InstallStepOutcome(false, captured.Errors.Count > 0
                ? string.Join(" ", captured.Errors)
                : $"The administrator '{administrator.UserName}' could not be created.");
    }

    /// <summary>
    /// The API's own Infrastructure registrations, pointed at the chosen database. The
    /// host's settings (Jwt, Seed defaults) are the base; the chosen database and the
    /// administrator are laid on top.
    /// </summary>
    private ServiceProvider BuildServices(
        string providerCode, string connectionString, SetupAdministrator? administrator, out CapturingLoggerProvider captured)
    {
        Dictionary<string, string?> overrides = new()
        {
            [DatabaseProviders.ConfigurationKey] = providerCode,
            ["ConnectionStrings:Default"] = connectionString
        };

        if (administrator is not null)
        {
            overrides["Seed:AdminUserName"] = administrator.UserName;
            overrides["Seed:AdminEmail"] = administrator.Email;
            overrides["Seed:AdminFullName"] = administrator.FullName;
            overrides["Seed:AdminPassword"] = administrator.Password;

            // They have just chosen it on the Setup page; asking again at first sign-in would be noise.
            overrides["Seed:AdminMustChangePassword"] = "false";
        }

        IConfiguration configuration = new ConfigurationBuilder()
            .AddConfiguration(_hostConfiguration)
            .AddInMemoryCollection(overrides)
            .Build();

        CapturingLoggerProvider capture = new(_hostLoggers);
        captured = capture;

        ServiceCollection services = new();

        services.AddLogging(logging =>
        {
            logging.ClearProviders();
            logging.SetMinimumLevel(LogLevel.Information);
            logging.AddProvider(capture);
        });

        // Identity's token providers need it; in the API, AddAuthentication registers it.
        services.AddDataProtection();

        services.AddInfrastructure(configuration);

        return services.BuildServiceProvider();
    }

    /// <summary>
    /// Passes every log entry on to the API's own loggers (and their filters) and keeps
    /// the errors, so a failed step can say what went wrong instead of "see the log".
    /// </summary>
    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        private readonly ILoggerFactory _forwardTo;

        public CapturingLoggerProvider(ILoggerFactory forwardTo) => _forwardTo = forwardTo;

        public List<string> Errors { get; } = [];

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(_forwardTo.CreateLogger(categoryName), Errors);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger : ILogger
        {
            private readonly ILogger _inner;
            private readonly List<string> _errors;

            public CapturingLogger(ILogger inner, List<string> errors)
            {
                _inner = inner;
                _errors = errors;
            }

            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => _inner.BeginScope(state);

            public bool IsEnabled(LogLevel logLevel) => logLevel >= LogLevel.Error || _inner.IsEnabled(logLevel);

            public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
                Func<TState, Exception?, string> formatter)
            {
                if (logLevel >= LogLevel.Error)
                {
                    lock (_errors)
                    {
                        _errors.Add(formatter(state, exception));
                    }
                }

                _inner.Log(logLevel, eventId, state, exception, formatter);
            }
        }
    }
}
