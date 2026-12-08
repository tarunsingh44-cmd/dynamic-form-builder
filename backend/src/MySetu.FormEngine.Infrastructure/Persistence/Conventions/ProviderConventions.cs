using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// Phase 12A — adapts the one model to the database it is running on.
///
/// The entity configurations are written once, in PostgreSQL's terms (jsonb,
/// "is_deleted = false", a check constraint that compares two predicates). On
/// PostgreSQL this class does nothing at all, so the PostgreSQL model is byte for
/// byte what earlier phases produced and no PostgreSQL migration is needed. On SQL
/// Server it rewrites exactly those spots, using the rules in
/// <see cref="SqlServerDialect"/>.
///
/// It runs last in OnModelCreating, after the snake_case names exist, because the
/// filters and constraints it rewrites refer to columns by those names.
/// </summary>
public static class ProviderConventions
{
    public static void ApplyProviderConventions(this ModelBuilder modelBuilder, DatabaseFacade database)
    {
        // Phase 12D — Oracle has its own set of rules (OracleConventions).
        if (DatabaseProviders.IsOracle(database.ProviderName))
        {
            OracleConventions.Apply(modelBuilder.Model);
            return;
        }

        if (!database.IsSqlServer())
        {
            return;
        }

        IMutableModel model = modelBuilder.Model;

        ApplySqlServerColumnTypes(model);
        ApplySqlServerIndexFilters(model);
        ApplySqlServerCheckConstraints(model);
        ApplySqlServerDeleteBehaviours(model);
    }

    /// <summary>jsonb → nvarchar(max), timestamptz → datetimeoffset. Explicit types only.</summary>
    private static void ApplySqlServerColumnTypes(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetProperties())
            {
                // The annotation, not GetColumnType(): only a type somebody configured
                // is PostgreSQL-specific; an unconfigured one is SQL Server's default.
                string? configured = property.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value as string;

                if (SqlServerDialect.TryTranslateColumnType(configured, out string sqlServerType))
                {
                    property.SetColumnType(sqlServerType);
                }
            }
        }
    }

    /// <summary>"is_deleted = false" → "[is_deleted] = 0", plus NULL handling on unique indexes.</summary>
    private static void ApplySqlServerIndexFilters(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            StoreObjectIdentifier? table = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            if (table is null)
            {
                continue;
            }

            foreach (IMutableIndex index in entity.GetIndexes())
            {
                string? filter = index.GetFilter();

                if (string.IsNullOrWhiteSpace(filter))
                {
                    // Unfiltered unique indexes over nullable columns (Identity's
                    // normalised names) get their IS NOT NULL from EF Core's own
                    // SQL Server convention.
                    continue;
                }

                string translated = SqlServerDialect.TranslateFilter(filter);

                if (translated == filter)
                {
                    continue;
                }

                if (index.IsUnique)
                {
                    IEnumerable<string> nullableColumns = index.Properties
                        .Where(p => p.IsNullable)
                        .Select(p => p.GetColumnName(table.Value) ?? p.Name);

                    translated = SqlServerDialect.RequireNotNull(translated, nullableColumns);
                }

                index.SetFilter(translated);
            }
        }
    }

    /// <summary>Rewrites check constraints T-SQL cannot parse.</summary>
    private static void ApplySqlServerCheckConstraints(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            foreach (IMutableCheckConstraint check in entity.GetCheckConstraints().ToList())
            {
                string translated = SqlServerDialect.TranslateCheckConstraint(check.Sql);

                if (translated == check.Sql)
                {
                    continue;
                }

                string modelName = check.ModelName;
                string? databaseName = check.Name;

                entity.RemoveCheckConstraint(modelName);

                IMutableCheckConstraint replacement = entity.AddCheckConstraint(modelName, translated);

                if (databaseName is not null)
                {
                    replacement.Name = databaseName;
                }
            }
        }
    }

    /// <summary>
    /// Keys SQL Server would refuse (a self-reference, or a second cascade path) stop
    /// cascading in the database and cascade in EF Core instead.
    /// </summary>
    internal static void ApplySqlServerDeleteBehaviours(IMutableModel model)
    {
        List<IMutableForeignKey> cascading = model.GetEntityTypes()
            .SelectMany(entity => entity.GetForeignKeys())
            .Where(fk => fk.DeleteBehavior is DeleteBehavior.Cascade or DeleteBehavior.SetNull)
            .Where(fk => fk.DeclaringEntityType.GetTableName() is not null
                         && fk.PrincipalEntityType.GetTableName() is not null)
            .ToList();

        List<SqlServerDialect.CascadeEdge> edges = cascading
            .Select((fk, i) => new SqlServerDialect.CascadeEdge(
                i.ToString(CultureInfo.InvariantCulture),
                TableKey(fk.PrincipalEntityType),
                TableKey(fk.DeclaringEntityType)))
            .ToList();

        foreach (string id in SqlServerDialect.FindCascadeConflicts(edges))
        {
            IMutableForeignKey fk = cascading[int.Parse(id, CultureInfo.InvariantCulture)];

            fk.DeleteBehavior = fk.DeleteBehavior == DeleteBehavior.SetNull
                ? DeleteBehavior.ClientSetNull
                : DeleteBehavior.ClientCascade;
        }
    }

    private static string TableKey(IReadOnlyEntityType entity)
        => $"{entity.GetSchema()}.{entity.GetTableName()}";
}
