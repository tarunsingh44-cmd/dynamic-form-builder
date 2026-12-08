using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MySetu.FormEngine.Infrastructure.Persistence.Conventions;

/// <summary>
/// Phase 12D — adapts the one model to Oracle, called from
/// <see cref="ProviderConventions.ApplyProviderConventions"/> only when the provider
/// is Oracle. The rules themselves are in <see cref="OracleDialect"/>.
///
///  1. jsonb → NCLOB.
///  2. Text with no length (only ASP.NET Identity's) → NVARCHAR2(2000), or (450) in
///     a key or index, because Oracle cannot compare, sort or DISTINCT an NCLOB.
///  3. Text columns allow NULL, because Oracle stores '' as NULL: a required text
///     saved empty would otherwise fail with ORA-01400. The application still checks
///     required values, and <see cref="Interceptors.OracleEmptyTextInterceptor"/>
///     reads NULL back as "" for properties declared as non-nullable string.
///  4. Filtered unique indexes ("unique among the rows not deleted") → unique
///     indexes on virtual columns that are NULL for the rows the filter leaves out.
///  5. The check constraint PostgreSQL writes as "(a IS NULL) &lt;&gt; (b IS NULL)".
///  6. The same delete rules as SQL Server: keys that would cascade along a second
///     path stop cascading in the database and cascade in EF Core, the way every
///     hard delete in the engine already works. Valid on every Oracle version.
/// </summary>
internal static class OracleConventions
{
    public static void Apply(IMutableModel model)
    {
        ApplyColumnTypes(model);
        BoundText(model);
        AllowEmptyText(model);
        ApplyIndexFilters(model);
        ApplyCheckConstraints(model);
        ProviderConventions.ApplySqlServerDeleteBehaviours(model);
    }

    private static void ApplyColumnTypes(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetProperties())
            {
                string? configured = property.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value as string;

                if (OracleDialect.TryTranslateColumnType(configured, out string oracleType))
                {
                    property.SetColumnType(oracleType);
                }
            }
        }
    }

    /// <summary>
    /// Text with no length gets one (450 in a key or index, 2000 otherwise), so it is
    /// NVARCHAR2 rather than NCLOB. Only ASP.NET Identity's columns have no length;
    /// every column of the engine's own has one already, or is JSON (NCLOB on purpose).
    /// </summary>
    private static void BoundText(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetDeclaredProperties())
            {
                if (property.ClrType != typeof(string))
                {
                    continue;
                }

                int? length = OracleDialect.DefaultTextLength(
                    property.GetMaxLength(),
                    property.FindAnnotation(RelationalAnnotationNames.ColumnType) is not null,
                    property.IsKey() || property.IsForeignKey() || property.IsIndex());

                if (length is int value)
                {
                    property.SetMaxLength(value);
                }
            }
        }
    }

    /// <summary>Required text columns become nullable, except keys and foreign keys.</summary>
    private static void AllowEmptyText(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            foreach (IMutableProperty property in entity.GetDeclaredProperties())
            {
                if (property.ClrType == typeof(string)
                    && !property.IsNullable
                    && !property.IsKey()
                    && !property.IsForeignKey())
                {
                    property.IsNullable = true;
                }
            }
        }
    }

    private static void ApplyIndexFilters(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes().ToList())
        {
            StoreObjectIdentifier? found = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            if (found is not { } table)
            {
                continue;
            }

            foreach (IMutableIndex index in entity.GetDeclaredIndexes().ToList())
            {
                string? filter = index.GetFilter();

                if (string.IsNullOrWhiteSpace(filter))
                {
                    continue;
                }

                List<string> indexColumns = index.Properties.Select(p => ColumnOf(p, table)).ToList();

                // A plain index may cover every row; and "x IS NOT NULL" on a one-column
                // unique index is what Oracle does anyway. Either way the filter just goes.
                if (!index.IsUnique || OracleDialect.IsOwnNotNullFilter(filter, indexColumns))
                {
                    index.SetFilter(null);
                    continue;
                }

                List<string> tableColumns = entity.GetProperties().Select(p => ColumnOf(p, table)).ToList();
                string condition = OracleDialect.TranslateCondition(filter, tableColumns);

                List<IMutableProperty> live = index.Properties
                    .Select(p => LiveColumn(entity, p, ColumnOf(p, table), condition, table))
                    .ToList();

                string? databaseName = index.GetDatabaseName();

                entity.RemoveIndex(index);

                IMutableIndex replacement = entity.AddIndex(live);
                replacement.IsUnique = true;

                if (databaseName is not null)
                {
                    replacement.SetDatabaseName(databaseName);
                }
            }
        }
    }

    /// <summary>
    /// A shadow property mapped to a virtual column: the original column while the
    /// condition holds, NULL otherwise. Oracle computes it; EF Core never writes it.
    /// </summary>
    private static IMutableProperty LiveColumn(
        IMutableEntityType entity, IMutableProperty source, string column, string condition, StoreObjectIdentifier table)
    {
        string sql = OracleDialect.WhenActive(condition, column);

        for (int attempt = 0; ; attempt++)
        {
            string name = OracleDialect.LiveColumnName(column, attempt);
            IMutableProperty? existing = entity.FindProperty(name);

            if (existing is not null)
            {
                if (existing.GetComputedColumnSql() == sql)
                {
                    return existing; // two indexes over the same column and condition share it
                }

                continue;
            }

            if (entity.GetProperties().Any(p => ColumnOf(p, table) == name))
            {
                continue;
            }

            Type clrType = source.ClrType;

            if (clrType.IsValueType && Nullable.GetUnderlyingType(clrType) is null)
            {
                clrType = typeof(Nullable<>).MakeGenericType(clrType);
            }

            IMutableProperty shadow = entity.AddProperty(name, clrType);
            shadow.IsNullable = true;
            shadow.SetColumnName(name);
            shadow.SetComputedColumnSql(sql);
            shadow.SetIsStored(false);
            shadow.ValueGenerated = ValueGenerated.OnAddOrUpdate;

            if (source.GetMaxLength() is int maxLength)
            {
                shadow.SetMaxLength(maxLength);
            }

            if (source.FindAnnotation(RelationalAnnotationNames.ColumnType)?.Value is string columnType)
            {
                shadow.SetColumnType(columnType);
            }

            if (source.GetValueConverter() is { } converter)
            {
                shadow.SetValueConverter(converter);
            }

            return shadow;
        }
    }

    private static void ApplyCheckConstraints(IMutableModel model)
    {
        foreach (IMutableEntityType entity in model.GetEntityTypes())
        {
            StoreObjectIdentifier? found = StoreObjectIdentifier.Create(entity, StoreObjectType.Table);

            if (found is not { } table)
            {
                continue;
            }

            List<string> columns = entity.GetProperties().Select(p => ColumnOf(p, table)).ToList();

            foreach (IMutableCheckConstraint check in entity.GetCheckConstraints().ToList())
            {
                string translated = OracleDialect.TranslateCheckConstraint(check.Sql, columns);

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

    private static string ColumnOf(IReadOnlyProperty property, StoreObjectIdentifier table)
        => property.GetColumnName(table) ?? property.GetColumnName();
}
