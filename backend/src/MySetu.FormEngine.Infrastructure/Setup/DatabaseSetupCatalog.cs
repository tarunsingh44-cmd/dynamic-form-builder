using System.Globalization;
using Microsoft.Data.SqlClient;
using MySetu.FormEngine.Infrastructure.Persistence;
using MySetu.FormEngine.Infrastructure.Persistence.Conventions;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>One choice in a select field.</summary>
public sealed record SetupFieldOption(string Value, string Label);

/// <summary>A field is shown only while another field has this value.</summary>
public sealed record SetupFieldCondition(string Field, string Value);

/// <summary>One input on the Setup page's database step. Type is text, number, password, select or checkbox.</summary>
public sealed record SetupField(
    string Key,
    string Label,
    string Type,
    bool Required,
    string? DefaultValue = null,
    string? Hint = null,
    IReadOnlyList<SetupFieldOption>? Options = null,
    SetupFieldCondition? VisibleWhen = null);

/// <summary>A database the engine can be installed on, and the fields its connection needs.</summary>
public sealed record SetupProvider(string Code, string Label, string Description, IReadOnlyList<SetupField> Fields);

/// <summary>
/// Phase 12B — what the Setup page asks for each database, and how the answers
/// become a connection string.
///
/// The Angular page draws whatever fields this returns, so adding a database (Oracle
/// later) is a new entry here and a provider in DatabaseProviders, with no change to
/// the page. Connection strings are always built with the driver's own builder,
/// never by joining text, so a value containing ';' cannot inject a setting.
/// </summary>
public static class DatabaseSetupCatalog
{
    public static IReadOnlyList<SetupProvider> Providers { get; } =
    [
        new SetupProvider(
            DatabaseProviders.PostgreSql,
            "PostgreSQL",
            "PostgreSQL 13 or newer.",
            [
                new SetupField("host", "Server", "text", true, "localhost", "Host name or IP address of the PostgreSQL server."),
                new SetupField("port", "Port", "number", true, "5432"),
                new SetupField("database", "Database name", "text", true, "formengine",
                    "Created during Install if it does not exist and the user is allowed to create databases."),
                new SetupField("username", "User name", "text", true, "postgres"),
                new SetupField("password", "Password", "password", true),
                new SetupField("sslMode", "SSL", "select", true, "Prefer", null,
                [
                    new SetupFieldOption("Prefer", "Use SSL when the server offers it"),
                    new SetupFieldOption("Require", "Always use SSL"),
                    new SetupFieldOption("Disable", "Never use SSL")
                ])
            ]),

        new SetupProvider(
            DatabaseProviders.SqlServer,
            "SQL Server",
            "SQL Server 2016 or newer, or Azure SQL.",
            [
                new SetupField("server", "Server", "text", true, "localhost",
                    @"Add the instance name if there is one (localhost\SQLEXPRESS) or a port (host,1433)."),
                new SetupField("database", "Database name", "text", true, "formengine",
                    "Created during Install if it does not exist and the login is allowed to create databases."),
                new SetupField("authentication", "Sign in with", "select", true, "sql", null,
                [
                    new SetupFieldOption("sql", "SQL Server login"),
                    new SetupFieldOption("windows", "Windows account the API runs as")
                ]),
                new SetupField("username", "User name", "text", true, null, null, null, new SetupFieldCondition("authentication", "sql")),
                new SetupField("password", "Password", "password", true, null, null, null, new SetupFieldCondition("authentication", "sql")),
                new SetupField("encrypt", "Encrypt the connection", "checkbox", false, "true"),
                new SetupField("trustServerCertificate", "Trust the server certificate", "checkbox", false, "false",
                    "Tick for a server with a self-signed certificate, for example a local install.")
            ]),

        // Phase 12D — Oracle. There is no "create database" here: the DBA creates a
        // schema (user) for the application, and Install creates the tables in it.
        new SetupProvider(
            DatabaseProviders.Oracle,
            "Oracle",
            "Oracle Database 19c or newer. Your DBA creates the schema first.",
            [
                new SetupField("host", "Server", "text", true, "localhost", "Host name or IP address of the Oracle server."),
                new SetupField("port", "Port", "number", true, "1521"),
                new SetupField("database", "Service name", "text", true, null,
                    "The database service, for example ORCLPDB1 or FREEPDB1."),
                new SetupField("username", "Schema (user)", "text", true, null,
                    "The schema your DBA created for this application. Install creates the tables in it."),
                new SetupField("password", "Password", "password", true)
            ])
    ];

    public static SetupProvider? Find(string? code)
    {
        string normalised;

        try
        {
            normalised = DatabaseProviders.Normalise(code);
        }
        catch (InvalidOperationException)
        {
            return null;
        }

        return Providers.FirstOrDefault(p => p.Code == normalised);
    }

    /// <summary>Required and number checks for the fields that are showing. Keys are the field keys.</summary>
    public static Dictionary<string, string[]> Validate(SetupProvider provider, IReadOnlyDictionary<string, string?> values)
    {
        Dictionary<string, string[]> errors = [];

        foreach (SetupField field in provider.Fields.Where(f => IsVisible(provider, f, values)))
        {
            string value = Value(provider, values, field.Key);

            if (field.Required && value.Length == 0)
            {
                errors[field.Key] = [$"{field.Label} is required."];
                continue;
            }

            if (field.Type == "number" && value.Length > 0
                && (!int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out int number) || number is < 1 or > 65535))
            {
                errors[field.Key] = [$"{field.Label} must be a number from 1 to 65535."];
            }

            if (field.Options is { Count: > 0 } options && value.Length > 0
                && !options.Any(o => o.Value.Equals(value, StringComparison.OrdinalIgnoreCase)))
            {
                errors[field.Key] = [$"{field.Label} has an unknown value."];
            }
        }

        return errors;
    }

    /// <summary>Builds the connection string. Call <see cref="Validate"/> first.</summary>
    public static string BuildConnectionString(SetupProvider provider, IReadOnlyDictionary<string, string?> values, int? connectTimeoutSeconds = null)
    {
        string Get(string key) => Value(provider, values, key);

        if (provider.Code == DatabaseProviders.SqlServer)
        {
            SqlConnectionStringBuilder sql = new()
            {
                DataSource = Get("server"),
                InitialCatalog = Get("database"),
                TrustServerCertificate = IsTrue(Get("trustServerCertificate"))
            };

            // By keyword: the property's type changed between SqlClient versions.
            sql["Encrypt"] = IsTrue(Get("encrypt")) ? "True" : "False";

            if (Get("authentication").Equals("windows", StringComparison.OrdinalIgnoreCase))
            {
                sql.IntegratedSecurity = true;
            }
            else
            {
                sql.UserID = Get("username");
                sql.Password = Get("password");
            }

            if (connectTimeoutSeconds is int timeout)
            {
                sql.ConnectTimeout = timeout;
            }

            return sql.ConnectionString;
        }

        if (provider.Code == DatabaseProviders.Oracle)
        {
            // By keyword, through the driver's own builder: a ';' in a value stays inside it.
            OracleConnectionStringBuilder oracle = new()
            {
                ["Data Source"] = OracleDialect.FormatEasyConnect(Get("host"), Get("port"), Get("database")),
                ["User Id"] = Get("username"),
                ["Password"] = Get("password")
            };

            if (connectTimeoutSeconds is int oracleTimeout)
            {
                oracle["Connection Timeout"] = oracleTimeout;
            }

            return oracle.ConnectionString;
        }

        NpgsqlConnectionStringBuilder npgsql = new()
        {
            Host = Get("host"),
            Port = int.Parse(Get("port"), CultureInfo.InvariantCulture),
            Database = Get("database"),
            Username = Get("username"),
            Password = Get("password"),
            SslMode = Enum.Parse<SslMode>(Get("sslMode"), ignoreCase: true)
        };

        if (connectTimeoutSeconds is int seconds)
        {
            npgsql.Timeout = seconds;
        }

        return npgsql.ConnectionString;
    }

    /// <summary>The same server and login, pointed at the server's own database (postgres / master).</summary>
    public static string ServerLevelConnectionString(string providerCode, string connectionString)
    {
        if (providerCode == DatabaseProviders.SqlServer)
        {
            return new SqlConnectionStringBuilder(connectionString) { InitialCatalog = "master" }.ConnectionString;
        }

        // Phase 12D — Oracle has no server-level database to fall back to; the schema is the login.
        if (providerCode == DatabaseProviders.Oracle)
        {
            return connectionString;
        }

        return new NpgsqlConnectionStringBuilder(connectionString) { Database = "postgres" }.ConnectionString;
    }

    /// <summary>The database name inside a connection string.</summary>
    public static string DatabaseName(string providerCode, string connectionString)
        => providerCode switch
        {
            DatabaseProviders.SqlServer => new SqlConnectionStringBuilder(connectionString).InitialCatalog,
            // Phase 12D — on Oracle the tables live in the schema, which is the login.
            DatabaseProviders.Oracle => OracleValue(new OracleConnectionStringBuilder(connectionString), "User Id"),
            _ => new NpgsqlConnectionStringBuilder(connectionString).Database ?? string.Empty
        };

    /// <summary>"SQL Server · localhost\SQLEXPRESS · formengine · Windows sign-in". Never contains the password.</summary>
    public static string Describe(SetupProvider provider, IReadOnlyDictionary<string, string?> values)
    {
        string Get(string key) => Value(provider, values, key);

        if (provider.Code == DatabaseProviders.SqlServer)
        {
            string login = Get("authentication").Equals("windows", StringComparison.OrdinalIgnoreCase)
                ? "Windows sign-in"
                : $"login {Get("username")}";

            return $"{provider.Label} · {Get("server")} · {Get("database")} · {login}";
        }

        if (provider.Code == DatabaseProviders.Oracle)
        {
            return $"{provider.Label} · {Get("host")}:{Get("port")}/{Get("database")} · schema {Get("username")}";
        }

        return $"{provider.Label} · {Get("host")}:{Get("port")} · {Get("database")} · user {Get("username")}";
    }

    // ------------------------------------------------------------ Phase 12C

    /// <summary>
    /// Phase 12C — the same fields for the Database page's Change connection, where the
    /// database must already exist: the Setup page's "created during Install" hint
    /// would be wrong there.
    /// </summary>
    public static SetupProvider ForConnectionChange(SetupProvider provider)
        => provider with
        {
            Fields = provider.Fields
                .Select(f => (provider.Code, f.Key) switch
                {
                    // Phase 12D — on Oracle the tables are in the schema, not the service.
                    (DatabaseProviders.Oracle, "username") =>
                        f with { Hint = "The same schema, which already has this application's tables." },
                    (DatabaseProviders.Oracle, _) => f,
                    (_, "database") =>
                        f with { Hint = "The same database, on its new server if it has moved. It must already have this application's tables." },
                    _ => f
                })
                .ToList()
        };

    /// <summary>
    /// Phase 12C — the field values inside an existing connection string, so the
    /// Database page can show and prefill them. The password IS included here; drop it
    /// with <see cref="WithoutPasswords"/> before anything goes to a browser.
    /// </summary>
    public static Dictionary<string, string?> ValuesFrom(string providerCode, string connectionString)
    {
        if (providerCode == DatabaseProviders.SqlServer)
        {
            SqlConnectionStringBuilder sql = new(connectionString);
            bool windows = sql.IntegratedSecurity;

            // By keyword, like BuildConnectionString: the property's type changed between
            // SqlClient versions. SqlClient 4+ encrypts unless told otherwise.
            string encrypt = sql.TryGetValue("Encrypt", out object? value) ? value?.ToString() ?? "True" : "True";
            bool encrypted = !(encrypt.Equals("False", StringComparison.OrdinalIgnoreCase)
                               || encrypt.Equals("Optional", StringComparison.OrdinalIgnoreCase));

            return new Dictionary<string, string?>
            {
                ["server"] = sql.DataSource,
                ["database"] = sql.InitialCatalog,
                ["authentication"] = windows ? "windows" : "sql",
                ["username"] = windows ? null : sql.UserID,
                ["password"] = windows ? null : sql.Password,
                ["encrypt"] = encrypted ? "true" : "false",
                ["trustServerCertificate"] = sql.TrustServerCertificate ? "true" : "false"
            };
        }

        if (providerCode == DatabaseProviders.Oracle)
        {
            OracleConnectionStringBuilder oracle = new(connectionString);
            string dataSource = OracleValue(oracle, "Data Source");

            // A TNS alias or a full descriptor has no single host to show: it is shown
            // whole as the server, and the service name is left for the person to fill in.
            bool parsed = OracleDialect.TryParseEasyConnect(dataSource, out string host, out string port, out string service);

            return new Dictionary<string, string?>
            {
                ["host"] = parsed ? host : dataSource,
                ["port"] = port,
                ["database"] = parsed ? service : string.Empty,
                ["username"] = OracleValue(oracle, "User Id"),
                ["password"] = OracleValue(oracle, "Password")
            };
        }

        NpgsqlConnectionStringBuilder npgsql = new(connectionString);

        return new Dictionary<string, string?>
        {
            ["host"] = npgsql.Host,
            ["port"] = npgsql.Port.ToString(CultureInfo.InvariantCulture),
            ["database"] = npgsql.Database,
            ["username"] = npgsql.Username,
            ["password"] = npgsql.Password,
            ["sslMode"] = npgsql.SslMode.ToString()
        };
    }

    /// <summary>The same values with every password-type field removed.</summary>
    public static Dictionary<string, string?> WithoutPasswords(SetupProvider provider, IReadOnlyDictionary<string, string?> values)
    {
        HashSet<string> secret = provider.Fields.Where(f => f.Type == "password").Select(f => f.Key).ToHashSet();
        return values.Where(kv => !secret.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
    }

    /// <summary>The same connection string with a connect timeout, for quick tests.</summary>
    public static string WithConnectTimeout(string providerCode, string connectionString, int seconds)
        => providerCode switch
        {
            DatabaseProviders.SqlServer => new SqlConnectionStringBuilder(connectionString) { ConnectTimeout = seconds }.ConnectionString,
            DatabaseProviders.Oracle => new OracleConnectionStringBuilder(connectionString) { ["Connection Timeout"] = seconds }.ConnectionString,
            _ => new NpgsqlConnectionStringBuilder(connectionString) { Timeout = seconds }.ConnectionString
        };

    /// <summary>Phase 12D — one keyword's value from an Oracle connection string, or "".</summary>
    private static string OracleValue(OracleConnectionStringBuilder builder, string keyword)
        => builder.TryGetValue(keyword, out object? value) ? value?.ToString() ?? string.Empty : string.Empty;

    private static bool IsVisible(SetupProvider provider, SetupField field, IReadOnlyDictionary<string, string?> values)
        => field.VisibleWhen is not { } condition
           || Value(provider, values, condition.Field).Equals(condition.Value, StringComparison.OrdinalIgnoreCase);

    /// <summary>The value sent, or the field's default when nothing was sent. Trimmed, except passwords.</summary>
    private static string Value(SetupProvider provider, IReadOnlyDictionary<string, string?> values, string key)
    {
        SetupField? field = provider.Fields.FirstOrDefault(f => f.Key == key);
        string? value = values.TryGetValue(key, out string? sent) && sent is not null ? sent : field?.DefaultValue;

        return field?.Type == "password" ? value ?? string.Empty : (value ?? string.Empty).Trim();
    }

    private static bool IsTrue(string value)
        => value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1";
}
