using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using MySetu.FormEngine.Domain.Common;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// Model-level conventions applied once, to every entity. This is why there are no
/// per-entity [Table]/[Column] attributes and no hand-written soft-delete filters:
/// adding a new entity in a later phase needs no extra plumbing here.
/// </summary>
public static class ModelBuilderExtensions
{
    /// <summary>
    /// Renames every table, column, key and index to snake_case so PostgreSQL never
    /// needs quoted identifiers, while C# keeps PascalCase.
    /// </summary>
    public static void ApplySnakeCaseNames(this ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType entity in modelBuilder.Model.GetEntityTypes())
        {
            if (entity.IsOwned() && entity.GetTableName() is null)
            {
                continue;
            }

            string? tableName = entity.GetTableName();
            if (tableName is not null)
            {
                entity.SetTableName(ToSnakeCase(tableName));
            }

            StoreObjectIdentifier? storeObject = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            foreach (IMutableProperty property in entity.GetProperties())
            {
                string columnName = storeObject is null
                    ? property.Name
                    : property.GetColumnName(storeObject.Value) ?? property.Name;

                property.SetColumnName(ToSnakeCase(columnName));
            }

            foreach (IMutableKey key in entity.GetKeys())
            {
                key.SetName(ToSnakeCase(key.GetName() ?? string.Empty));
            }

            foreach (IMutableForeignKey fk in entity.GetForeignKeys())
            {
                fk.SetConstraintName(ToSnakeCase(fk.GetConstraintName() ?? string.Empty));
            }

            foreach (IMutableIndex index in entity.GetIndexes())
            {
                index.SetDatabaseName(ToSnakeCase(index.GetDatabaseName() ?? string.Empty));
            }
        }
    }

    /// <summary>
    /// Adds "IsDeleted = false" as a global query filter to every ISoftDeletable
    /// entity, so no read path can accidentally surface deleted configuration.
    /// </summary>
    public static void ApplySoftDeleteQueryFilters(this ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType entity in modelBuilder.Model.GetEntityTypes())
        {
            if (!typeof(ISoftDeletable).IsAssignableFrom(entity.ClrType) || entity.BaseType is not null)
            {
                continue;
            }

            ParameterExpression parameter = Expression.Parameter(entity.ClrType, "e");
            MemberExpression isDeleted = Expression.Property(parameter, nameof(ISoftDeletable.IsDeleted));
            LambdaExpression filter = Expression.Lambda(Expression.Not(isDeleted), parameter);

            modelBuilder.Entity(entity.ClrType).HasQueryFilter(filter);
        }
    }

    /// <summary>
    /// PostgreSQL stores timestamptz in UTC; make sure every DateTimeOffset round-trips
    /// as UTC regardless of the server's local zone.
    /// </summary>
    public static void ApplyUtcDateTimeConventions(this ModelBuilder modelBuilder)
    {
        foreach (IMutableEntityType entity in modelBuilder.Model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetProperties())
            {
                if (property.ClrType == typeof(DateTimeOffset) || property.ClrType == typeof(DateTimeOffset?))
                {
                    property.SetColumnType("timestamptz");
                }
            }
        }
    }

    private static string ToSnakeCase(string name) => SnakeCaseNamer.ToSnakeCase(name);
}
