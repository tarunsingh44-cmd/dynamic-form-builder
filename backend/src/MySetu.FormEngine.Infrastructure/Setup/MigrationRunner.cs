using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Setup;

public sealed record MigrationLists(IReadOnlyList<MigrationDto> Applied, IReadOnlyList<MigrationDto> Pending);

public interface IMigrationRunner
{
    /// <summary>What the database has applied, and what this build has that it has not.</summary>
    Task<MigrationLists> ListAsync(CancellationToken ct);

    /// <summary>Brings the database up to (and including) one migration.</summary>
    Task ApplyAsync(string migrationId, CancellationToken ct);
}

/// <summary>
/// Phase 12C — EF Core's own migration machinery against the API's own DbContext and
/// connection, the same that runs at startup when Seed:ApplyMigrationsOnStartup is on.
/// Each call gets its own scope, so it is safe from a background job.
/// </summary>
public sealed class EfMigrationRunner : IMigrationRunner
{
    private readonly IServiceScopeFactory _scopes;

    public EfMigrationRunner(IServiceScopeFactory scopes) => _scopes = scopes;

    public async Task<MigrationLists> ListAsync(CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        IEnumerable<string> applied = await db.Database.GetAppliedMigrationsAsync(ct);
        IEnumerable<string> pending = await db.Database.GetPendingMigrationsAsync(ct);

        return new MigrationLists(
            applied.Select(MigrationNames.Describe).ToList(),
            pending.Select(MigrationNames.Describe).ToList());
    }

    public async Task ApplyAsync(string migrationId, CancellationToken ct)
    {
        await using AsyncServiceScope scope = _scopes.CreateAsyncScope();
        AppDbContext db = scope.ServiceProvider.GetRequiredService<AppDbContext>();

        await db.GetService<IMigrator>().MigrateAsync(migrationId, ct);
    }
}
