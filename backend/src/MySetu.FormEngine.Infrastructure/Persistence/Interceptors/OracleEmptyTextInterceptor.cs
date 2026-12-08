using System.Collections.Concurrent;
using System.Reflection;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace MySetu.FormEngine.Infrastructure.Persistence.Interceptors;

/// <summary>
/// Phase 12D — Oracle only. Oracle stores an empty string as NULL, so a text the
/// application saved as "" comes back as NULL. For every property declared as a
/// non-nullable string (string, not string?), this puts the "" back when an entity
/// is loaded, so the rest of the engine never sees a null it did not expect.
///
/// Registered only when Database:Provider is Oracle; PostgreSQL and SQL Server keep
/// "" as "" and never run this.
/// </summary>
public sealed class OracleEmptyTextInterceptor : IMaterializationInterceptor
{
    public static readonly OracleEmptyTextInterceptor Instance = new();

    private readonly ConcurrentDictionary<IEntityType, Action<object>?> _fixers = new();

    private OracleEmptyTextInterceptor()
    {
    }

    public object InitializedInstance(MaterializationInterceptionData materializationData, object entity)
    {
        _fixers.GetOrAdd(materializationData.EntityType, Build)?.Invoke(entity);
        return entity;
    }

    private static Action<object>? Build(IEntityType entityType)
    {
        // Not thread-safe, so one per type; built once per entity type.
        NullabilityInfoContext nullability = new();
        List<(Func<object, object?> Get, Action<object, object?> Set)> accessors = [];

        foreach (IProperty property in entityType.GetProperties())
        {
            if (property.ClrType != typeof(string) || property.PropertyInfo is not { } info)
            {
                continue; // shadow properties and non-text columns
            }

            if (nullability.Create(info).WriteState != NullabilityState.NotNull)
            {
                continue; // string? — NULL is a legitimate value
            }

            if (property.FieldInfo is { } field)
            {
                accessors.Add((field.GetValue, field.SetValue));
            }
            else if (info.CanWrite)
            {
                accessors.Add((info.GetValue, info.SetValue));
            }
        }

        if (accessors.Count == 0)
        {
            return null;
        }

        return entity =>
        {
            foreach ((Func<object, object?> get, Action<object, object?> set) in accessors)
            {
                if (get(entity) is null)
                {
                    set(entity, string.Empty);
                }
            }
        };
    }
}
