using System.Reflection;

namespace MySetu.FormEngine.Infrastructure.Persistence;

/// <summary>
/// Phase 12D — tells Oracle's EF Core provider to write SQL and column types as
/// Oracle Database 19c understands them, so one set of migrations works on 19c, 21c
/// and 23ai alike. (Left at its default, provider 23 assumes Oracle 23ai and maps
/// bool to the BOOLEAN type, which 19c and 21c do not have.)
///
/// The call is UseOracleSQLCompatibility(OracleSQLCompatibility.DatabaseVersion19).
/// It is made by name because the enum's namespace has moved between provider
/// releases, and the method took a string before it took the enum; this way the
/// project compiles against any of them. If the method is missing altogether the
/// API stops at startup and says so, rather than silently creating BOOLEAN columns.
/// </summary>
public static class OracleCompatibility
{
    public const string MethodName = "UseOracleSQLCompatibility";
    public const string Version = "DatabaseVersion19";

    public static void UseDatabaseVersion19(object oracleOptionsBuilder)
    {
        Type builderType = oracleOptionsBuilder.GetType();

        // An instance method on OracleDbContextOptionsBuilder ...
        MethodInfo? method = builderType.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .FirstOrDefault(m => m.Name == MethodName && m.GetParameters().Length == 1);

        if (method is not null)
        {
            method.Invoke(oracleOptionsBuilder, [Argument(method.GetParameters()[0].ParameterType)]);
            return;
        }

        // ... or an extension method in the provider's assembly.
        method = LoadableTypes(builderType.Assembly)
            .Where(t => t.IsAbstract && t.IsSealed)
            .SelectMany(t => t.GetMethods(BindingFlags.Public | BindingFlags.Static))
            .FirstOrDefault(m => m.Name == MethodName
                                 && m.GetParameters() is { Length: 2 } p
                                 && p[0].ParameterType.IsAssignableFrom(builderType));

        if (method is null)
        {
            throw new InvalidOperationException(
                $"Oracle's EF Core provider has no {MethodName}. Use Oracle.EntityFrameworkCore 9.x, as listed in Directory.Packages.props.");
        }

        method.Invoke(null, [oracleOptionsBuilder, Argument(method.GetParameters()[1].ParameterType)]);
    }

    private static IEnumerable<Type> LoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException e)
        {
            return e.Types.OfType<Type>();
        }
    }

    private static object Argument(Type parameterType)
        => parameterType.IsEnum
            ? Enum.Parse(parameterType, Version)
            : "19"; // the string form used by older provider releases
}
