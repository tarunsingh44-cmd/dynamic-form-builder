using Microsoft.Extensions.DependencyInjection.Extensions;
using MySetu.FormEngine.Infrastructure.Setup;

namespace MySetu.FormEngine.Api.Setup;

/// <summary>Phase 12C — registrations for the Database page (Administration › Database).</summary>
public static class DatabaseAdministration
{
    public static IServiceCollection AddDatabaseAdministration(
        this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        // TryAdd throughout: a test host can put its own in first.
        services.TryAddSingleton(SetupPaths.From(configuration, environment.ContentRootPath));
        services.TryAddSingleton<IDatabaseConnectionTester, DatabaseConnectionTester>();
        services.TryAddSingleton<IMigrationRunner, EfMigrationRunner>();
        services.TryAddSingleton<DatabaseAdminService>();

        return services;
    }
}
