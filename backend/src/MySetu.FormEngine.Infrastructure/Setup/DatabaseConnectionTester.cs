using System.Data.Common;
using System.Globalization;
using Microsoft.Data.SqlClient;
using MySetu.FormEngine.Infrastructure.Persistence;
using Npgsql;
using Oracle.ManagedDataAccess.Client;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>
/// What "Test connection" found. Ok is true when the server and login work, even if
/// the database itself does not exist yet (Install creates it).
/// </summary>
public sealed record ConnectionTestResult(
    bool Ok,
    string Message,
    string? ServerVersion = null,
    bool DatabaseExists = false,
    bool HasEngineTables = false,
    int? UserCount = null);

public interface IDatabaseConnectionTester
{
    Task<ConnectionTestResult> TestAsync(string providerCode, string connectionString, CancellationToken ct);
}

/// <summary>
/// Phase 12B — opens a plain connection with the driver (no EF Core, no model), so a
/// test touches nothing. When the database is missing it tries the server's own
/// database (postgres / master) to tell "wrong password" apart from "not created yet".
/// </summary>
public sealed class DatabaseConnectionTester : IDatabaseConnectionTester
{
    public async Task<ConnectionTestResult> TestAsync(string providerCode, string connectionString, CancellationToken ct)
    {
        string databaseName = DatabaseSetupCatalog.DatabaseName(providerCode, connectionString);

        try
        {
            await using DbConnection connection = Create(providerCode, connectionString);
            await connection.OpenAsync(ct);

            string version = connection.ServerVersion;

            bool hasEngineTables = await CountAsync(connection, providerCode switch
            {
                DatabaseProviders.SqlServer => "SELECT COUNT(*) FROM INFORMATION_SCHEMA.TABLES WHERE TABLE_NAME = 'app_users'",
                // Phase 12D — Oracle has no information_schema; the schema's own tables are in user_tables.
                DatabaseProviders.Oracle => "SELECT COUNT(*) FROM user_tables WHERE table_name = 'app_users'",
                _ => "SELECT COUNT(*) FROM information_schema.tables WHERE table_name = 'app_users'"
            }, ct) > 0;

            // Oracle keeps the lower-case name only in double quotes.
            int? users = hasEngineTables
                ? await CountAsync(connection, providerCode == DatabaseProviders.Oracle
                    ? "SELECT COUNT(*) FROM \"app_users\""
                    : "SELECT COUNT(*) FROM app_users", ct)
                : null;

            string message = hasEngineTables
                ? $"Connected. '{databaseName}' already has the Form Engine tables ({users} user(s)). Install brings it up to date and keeps its data."
                : $"Connected. '{databaseName}' exists and has no Form Engine tables yet.";

            return new ConnectionTestResult(true, message, version, DatabaseExists: true, hasEngineTables, users);
        }
        catch (Exception ex) when (IsMissingDatabase(ex))
        {
            try
            {
                await using DbConnection server = Create(providerCode,
                    DatabaseSetupCatalog.ServerLevelConnectionString(providerCode, connectionString));
                await server.OpenAsync(ct);

                return new ConnectionTestResult(
                    true,
                    $"Connected to the server. The database '{databaseName}' does not exist yet; Install will create it.",
                    server.ServerVersion,
                    DatabaseExists: false);
            }
            catch (Exception inner)
            {
                return new ConnectionTestResult(false, Describe(inner));
            }
        }
        catch (Exception ex)
        {
            return new ConnectionTestResult(false, Describe(ex));
        }
    }

    private static DbConnection Create(string providerCode, string connectionString)
        => providerCode switch
        {
            DatabaseProviders.SqlServer => new SqlConnection(connectionString),
            DatabaseProviders.Oracle => new OracleConnection(connectionString),
            _ => new NpgsqlConnection(connectionString)
        };

    private static async Task<int> CountAsync(DbConnection connection, string sql, CancellationToken ct)
    {
        await using DbCommand command = connection.CreateCommand();
        command.CommandText = sql;

        object? value = await command.ExecuteScalarAsync(ct);
        return value is null or DBNull ? 0 : Convert.ToInt32(value, CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// PostgreSQL 3D000 "database does not exist"; SQL Server 4060 "cannot open database".
    /// Never on Oracle: the schema is the login, so a missing one is a failed sign-in.
    /// </summary>
    private static bool IsMissingDatabase(Exception ex)
        => ex is PostgresException { SqlState: "3D000" }
           || (ex is SqlException sql && sql.Number == 4060);

    /// <summary>The driver's message, plus the underlying cause when it adds something (e.g. "No such host").</summary>
    private static string Describe(Exception ex)
    {
        string message = ex.Message.Trim();

        if (ex.InnerException is { } inner && !message.Contains(inner.Message.Trim(), StringComparison.Ordinal))
        {
            message = $"{message} {inner.Message.Trim()}";
        }

        return message;
    }
}
