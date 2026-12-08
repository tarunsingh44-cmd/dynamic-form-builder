namespace MySetu.FormEngine.Infrastructure.Persistence;

/// <summary>
/// Phase 12A — which database the engine runs on, chosen by configuration:
///
///   "Database": { "Provider": "PostgreSQL" }     (the default)
///   "Database": { "Provider": "SqlServer" }
///   "Database": { "Provider": "Oracle" }        (Phase 12D)
///
/// The connection string stays where it always was, ConnectionStrings:Default.
///
/// Deliberately free of EF Core: the smoke checks link this file directly, the same
/// way they link the snake_case namer, so the spelling rules are tested on a build
/// agent with no package feed.
/// </summary>
public static class DatabaseProviders
{
    /// <summary>Configuration key that picks the provider.</summary>
    public const string ConfigurationKey = "Database:Provider";

    public const string PostgreSql = "PostgreSQL";
    public const string SqlServer = "SqlServer";

    /// <summary>Phase 12D — Oracle Database 19c or newer.</summary>
    public const string Oracle = "Oracle";

    /// <summary>Phase 12D — where Oracle's migrations live, beside SQL Server's.</summary>
    public const string OracleMigrationsAssembly = "MySetu.FormEngine.Migrations.Oracle";

    /// <summary>
    /// Phase 12D — DatabaseFacade.ProviderName for Oracle's EF Core provider (the
    /// provider's assembly name). Compared by name so code that only needs to know
    /// "is this Oracle?" does not depend on the provider's extension methods.
    /// </summary>
    public const string OracleEfProviderName = "Oracle.EntityFrameworkCore";

    /// <summary>Phase 12D — true when EF Core is running on Oracle.</summary>
    public static bool IsOracle(string? efProviderName)
        => string.Equals(efProviderName, OracleEfProviderName, StringComparison.Ordinal);

    /// <summary>
    /// Where SQL Server's migrations live. PostgreSQL's stay in the Infrastructure
    /// project, exactly where every earlier phase put them, so an existing database
    /// sees no change at all.
    /// </summary>
    public const string SqlServerMigrationsAssembly = "MySetu.FormEngine.Migrations.SqlServer";

    /// <summary>Same history table name on every provider.</summary>
    public const string MigrationsHistoryTable = "__ef_migrations_history";

    /// <summary>
    /// Phase 12D — a connection string of the right shape for "dotnet ef migrations
    /// add", which builds the model and never connects. Program.cs uses it only under
    /// dotnet ef and only when no connection string is configured (a development
    /// machine where Setup has not run), so dotnet ef finds the DbContext.
    /// </summary>
    public static string DesignTimeConnectionString(string provider)
        => provider switch
        {
            SqlServer => "Server=localhost;Database=formengine;Trusted_Connection=True;TrustServerCertificate=True",
            Oracle => "User Id=formengine;Password=design-time-only;Data Source=localhost:1521/FREEPDB1",
            _ => "Host=localhost;Port=5432;Database=formengine;Username=formengine;Password=design-time-only"
        };

    /// <summary>
    /// Turns what an administrator typed into one of the supported names. Missing or
    /// blank means PostgreSQL, so every deployment from before this phase keeps
    /// working without touching its settings. Anything unknown stops the API at
    /// startup with a message that says what to write instead — a typo must never
    /// silently fall back to a different database.
    /// </summary>
    public static string Normalise(string? configured)
    {
        string value = (configured ?? string.Empty).Trim().Replace(" ", string.Empty).ToLowerInvariant();

        return value switch
        {
            "" or "postgresql" or "postgres" or "npgsql" or "pgsql" => PostgreSql,
            "sqlserver" or "mssql" or "azuresql" => SqlServer,
            "oracle" or "oracledb" or "odp" => Oracle,
            _ => throw new InvalidOperationException(
                $"{ConfigurationKey} is '{configured}', which is not supported. " +
                $"Use '{PostgreSql}', '{SqlServer}' or '{Oracle}'.")
        };
    }
}
