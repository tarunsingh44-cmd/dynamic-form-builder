using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Diagnostics;
using MySetu.FormEngine.Application.Abstractions;
using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Stamps audit columns and converts hard deletes into soft deletes for every
/// entity in the model. Because it runs at SaveChanges level, no service, controller
/// or future module has to remember to do it.
/// </summary>
public sealed class AuditingSaveChangesInterceptor : SaveChangesInterceptor
{
    private readonly ICurrentUser _currentUser;
    private readonly IDateTimeProvider _clock;

    public AuditingSaveChangesInterceptor(ICurrentUser currentUser, IDateTimeProvider clock)
    {
        _currentUser = currentUser;
        _clock = clock;
    }

    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result)
    {
        Apply(eventData.Context);
        return base.SavingChanges(eventData, result);
    }

    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        Apply(eventData.Context);
        return base.SavingChangesAsync(eventData, result, cancellationToken);
    }

    private void Apply(DbContext? context)
    {
        if (context is null)
        {
            return;
        }

        DateTimeOffset now = _clock.UtcNow;
        Guid? userId = _currentUser.UserId;

        foreach (EntityEntry entry in context.ChangeTracker.Entries())
        {
            if (entry.Entity is IAuditable auditable)
            {
                switch (entry.State)
                {
                    case EntityState.Added:
                        auditable.CreatedAtUtc = now;
                        auditable.CreatedBy ??= userId;
                        break;

                    case EntityState.Modified:
                        auditable.ModifiedAtUtc = now;
                        auditable.ModifiedBy = userId;
                        break;
                }
            }

            // A delete on configuration that submissions may reference becomes logical.
            if (entry.State == EntityState.Deleted && entry.Entity is ISoftDeletable deletable)
            {
                entry.State = EntityState.Modified;
                deletable.IsDeleted = true;
                deletable.DeletedAtUtc = now;
                deletable.DeletedBy = userId;

                if (entry.Entity is IAuditable stamped)
                {
                    stamped.ModifiedAtUtc = now;
                    stamped.ModifiedBy = userId;
                }
            }
        }
    }
}
