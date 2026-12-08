using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;

namespace MySetu.FormEngine.Infrastructure.Persistence;

/// <summary>
/// Phase 12A — EF Core builds the model once per DbContext type and caches it. The
/// model now differs by provider (see ProviderConventions), so the provider is part
/// of the cache key; otherwise a process that ever opened both a PostgreSQL and a
/// SQL Server context (the setup page in Phase 12B does) would hand one of them the
/// other's model.
/// </summary>
internal sealed class ProviderAwareModelCacheKeyFactory : IModelCacheKeyFactory
{
    public object Create(DbContext context, bool designTime)
        => (context.GetType(), context.Database.ProviderName, designTime);
}
