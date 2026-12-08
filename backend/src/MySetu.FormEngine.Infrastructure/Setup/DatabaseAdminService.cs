using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.CommandLine;
using Microsoft.Extensions.Configuration.EnvironmentVariables;
using Microsoft.Extensions.Configuration.Memory;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using MySetu.FormEngine.Application.Common;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>Where ConnectionStrings:Default comes from, and whether this screen can change it.</summary>
public sealed record SettingsSourceDto(string Description, string? File, bool CanChange, string? Reason);

/// <summary>A pending-update run. State is running, succeeded or failed.</summary>
public sealed record MigrationJobDto(
    string State,
    int Total,
    int Done,
    string? Current,
    string? Error,
    IReadOnlyList<string> Applied,
    string StartedBy,
    DateTimeOffset StartedAtUtc,
    DateTimeOffset? FinishedAtUtc);

/// <summary>GET /api/system/database. Never carries the password.</summary>
public sealed record DatabaseStatusDto(
    string Provider,
    string ProviderLabel,
    string Server,
    string Database,
    string Login,
    SettingsSourceDto Source,
    bool Connected,
    string ConnectionMessage,
    string? ServerVersion,
    bool ApplyMigrationsOnStartup,
    IReadOnlyList<MigrationDto> Applied,
    IReadOnlyList<MigrationDto> Pending,
    string? MigrationsError,
    SetupProvider Fields,
    IReadOnlyDictionary<string, string?> CurrentValues,
    MigrationJobDto? Migration);

public sealed class ApplyMigrationsRequest
{
    /// <summary>The person confirms there is a current backup. Required.</summary>
    public bool BackupConfirmed { get; set; }
}

public sealed class DatabaseConnectionRequest
{
    /// <summary>Field values for the current provider. A blank password keeps the current one.</summary>
    public Dictionary<string, string?> Values { get; set; } = [];
}

public sealed record ChangeConnectionResultDto(bool Restarting, string Target);

/// <summary>
/// Phase 12C — the Database page's server side: what the engine runs on, its
/// migrations, applying pending ones, and pointing the engine at the same database
/// somewhere else (a moved server, a new password).
///
/// Deliberately narrow:
///  - the database TYPE never changes here — a different type would be an empty
///    database, which is a new installation (the Setup page), not a setting;
///  - a new connection is only accepted when it reaches a database that already has
///    this engine's tables;
///  - the password is never sent to the browser; a blank password keeps the current one;
///  - a connection string set by an environment variable or the command line is not
///    changed here, because it would override whatever this screen saved.
/// Every change is logged with the person who made it.
/// </summary>
public sealed class DatabaseAdminService
{
    private readonly IConfiguration _configuration;
    private readonly SetupPaths _paths;
    private readonly IDatabaseConnectionTester _tester;
    private readonly IMigrationRunner _migrations;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<DatabaseAdminService> _logger;

    private readonly object _gate = new();
    private MigrationJob? _job;

    /// <summary>Set once new connection details are saved; the API is about to stop.</summary>
    private bool _restarting;

    public DatabaseAdminService(
        IConfiguration configuration,
        SetupPaths paths,
        IDatabaseConnectionTester tester,
        IMigrationRunner migrations,
        IHostApplicationLifetime lifetime,
        ILogger<DatabaseAdminService> logger)
    {
        _configuration = configuration;
        _paths = paths;
        _tester = tester;
        _migrations = migrations;
        _lifetime = lifetime;
        _logger = logger;
    }

    public async Task<DatabaseStatusDto> GetStatusAsync(CancellationToken ct)
    {
        (SetupProvider provider, string connectionString) = Current();
        Dictionary<string, string?> values = DatabaseSetupCatalog.ValuesFrom(provider.Code, connectionString);

        ConnectionTestResult test = await _tester.TestAsync(
            provider.Code, DatabaseSetupCatalog.WithConnectTimeout(provider.Code, connectionString, 10), ct);

        IReadOnlyList<MigrationDto> applied = [];
        IReadOnlyList<MigrationDto> pending = [];
        string? migrationsError = null;

        if (test.Ok && test.DatabaseExists)
        {
            try
            {
                MigrationLists lists = await _migrations.ListAsync(ct);
                applied = lists.Applied;
                pending = lists.Pending;
            }
            catch (Exception ex)
            {
                migrationsError = ex.GetBaseException().Message;
            }
        }

        bool windows = string.Equals(values.GetValueOrDefault("authentication"), "windows", StringComparison.OrdinalIgnoreCase);

        // The tester words its messages for the Setup page ("Install will create it");
        // this page says what it means for a running installation.
        string message = test switch
        {
            { Ok: true, DatabaseExists: true } => "Connected.",
            { Ok: true } => $"The server answered, but the database '{values.GetValueOrDefault("database")}' does not exist on it.",
            _ => test.Message
        };

        return new DatabaseStatusDto(
            provider.Code,
            provider.Label,
            provider.Code == DatabaseProviders.SqlServer
                ? values.GetValueOrDefault("server") ?? string.Empty
                : $"{values.GetValueOrDefault("host")}:{values.GetValueOrDefault("port")}",
            values.GetValueOrDefault("database") ?? string.Empty,
            windows ? "Windows sign-in" : values.GetValueOrDefault("username") ?? string.Empty,
            DescribeSource(),
            test.Ok && test.DatabaseExists,
            message,
            test.ServerVersion,
            _configuration.GetValue("Seed:ApplyMigrationsOnStartup", true),
            applied,
            pending,
            migrationsError,
            DatabaseSetupCatalog.ForConnectionChange(provider),
            DatabaseSetupCatalog.WithoutPasswords(provider, values),
            CurrentMigration());
    }

    /// <summary>Tests the connection the engine is using now.</summary>
    public Task<ConnectionTestResult> TestCurrentAsync(CancellationToken ct)
    {
        (SetupProvider provider, string connectionString) = Current();
        return _tester.TestAsync(provider.Code, DatabaseSetupCatalog.WithConnectTimeout(provider.Code, connectionString, 10), ct);
    }

    /// <summary>Tests proposed details for the current provider. A blank password means the current one.</summary>
    public async Task<Result<ConnectionTestResult>> TestProposedAsync(DatabaseConnectionRequest request, CancellationToken ct)
    {
        Result<(SetupProvider Provider, Dictionary<string, string?> Values)> proposed = Resolve(request);

        if (proposed.Failed)
        {
            return Result<ConnectionTestResult>.Failure(proposed.Error!);
        }

        string connectionString = DatabaseSetupCatalog.BuildConnectionString(proposed.Value.Provider, proposed.Value.Values, connectTimeoutSeconds: 10);
        return Result.Success(await _tester.TestAsync(proposed.Value.Provider.Code, connectionString, ct));
    }

    /// <summary>
    /// Saves new details for the same database and restarts the API on them. Refused
    /// unless the details reach a database that already has this engine's tables.
    /// </summary>
    public async Task<Result<ChangeConnectionResultDto>> ChangeConnectionAsync(
        DatabaseConnectionRequest request, string actor, CancellationToken ct)
    {
        SettingsSourceDto source = DescribeSource();

        if (!source.CanChange)
        {
            return Result<ChangeConnectionResultDto>.Failure(new AppError(
                "connection_not_changeable", source.Reason ?? "The connection cannot be changed here.", ErrorKind.Conflict));
        }

        if (CurrentMigration() is { State: "running" })
        {
            return Result<ChangeConnectionResultDto>.Failure(new AppError(
                "update_running", "Database updates are being applied. Wait for them to finish.", ErrorKind.Conflict));
        }

        Result<(SetupProvider Provider, Dictionary<string, string?> Values)> proposed = Resolve(request);

        if (proposed.Failed)
        {
            return Result<ChangeConnectionResultDto>.Failure(proposed.Error!);
        }

        SetupProvider provider = proposed.Value.Provider;
        Dictionary<string, string?> values = proposed.Value.Values;

        ConnectionTestResult test = await _tester.TestAsync(
            provider.Code, DatabaseSetupCatalog.BuildConnectionString(provider, values, connectTimeoutSeconds: 10), ct);

        if (!test.Ok)
        {
            return Result<ChangeConnectionResultDto>.Failure(new AppError("connection_failed", test.Message, ErrorKind.Validation));
        }

        if (!test.DatabaseExists || !test.HasEngineTables)
        {
            return Result<ChangeConnectionResultDto>.Failure(new AppError(
                "not_this_application",
                "That database does not have this application's tables, so it is not the same installation. " +
                "To start a new installation on an empty database, use the Setup page on a new server.",
                ErrorKind.Validation));
        }

        // Checked again under the lock: updates may have started while the test ran,
        // and nothing may start between here and the restart.
        lock (_gate)
        {
            if (_restarting || _job is { State: "running" })
            {
                return Result<ChangeConnectionResultDto>.Failure(new AppError(
                    _restarting ? "restarting" : "update_running",
                    _restarting
                        ? "The connection was just changed and the API is restarting."
                        : "Database updates are being applied. Wait for them to finish.",
                    ErrorKind.Conflict));
            }

            _restarting = true;
        }

        string description = DatabaseSetupCatalog.Describe(provider, values);
        string connectionString = DatabaseSetupCatalog.BuildConnectionString(provider, values);

        try
        {
            // The settings in use until now, kept for a manual rollback.
            if (File.Exists(_paths.SettingsFile))
            {
                File.Copy(_paths.SettingsFile, Path.Combine(_paths.DataDirectory, "database.settings.previous.json"), overwrite: true);
            }

            SetupSettingsStore.Save(_paths, provider.Code, connectionString, description);
        }
        catch
        {
            // Not saved (a read-only folder, say): nothing changes, and the page may try again.
            lock (_gate)
            {
                _restarting = false;
            }

            throw;
        }

        _logger.LogWarning(
            "Database connection changed by {Actor} to {Target}. The API restarts now to use it.", actor, description);

        _ = RestartSoonAsync();

        return Result.Success(new ChangeConnectionResultDto(true, description));
    }

    /// <summary>Starts applying every pending migration in the background, in order.</summary>
    public async Task<Result<MigrationJobDto>> StartMigrationsAsync(ApplyMigrationsRequest request, string actor, CancellationToken ct)
    {
        if (!request.BackupConfirmed)
        {
            return Result<MigrationJobDto>.Failure(new AppError(
                "validation_failed",
                "Confirm that there is a current backup of the database first.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { ["backupConfirmed"] = ["Confirm that there is a current backup."] }));
        }

        MigrationLists lists = await _migrations.ListAsync(ct);

        if (lists.Pending.Count == 0)
        {
            return Result<MigrationJobDto>.Failure(new AppError(
                "nothing_pending", "The database is already up to date.", ErrorKind.Conflict));
        }

        MigrationJob job = new(lists.Pending.Select(m => m.Id).ToList(), actor);

        lock (_gate)
        {
            if (_restarting)
            {
                return Result<MigrationJobDto>.Failure(new AppError(
                    "restarting", "The connection was just changed and the API is restarting. Try again in a moment.", ErrorKind.Conflict));
            }

            if (_job is { State: "running" })
            {
                return Result<MigrationJobDto>.Failure(new AppError(
                    "update_running", "Database updates are already being applied.", ErrorKind.Conflict));
            }

            _job = job;
        }

        _logger.LogWarning("Database updates started by {Actor}: {Migrations}.", actor, string.Join(", ", job.Ids));

        _ = Task.Run(() => RunMigrationsAsync(job));

        return Result.Success(job.Snapshot());
    }

    public MigrationJobDto? CurrentMigration()
    {
        lock (_gate)
        {
            return _job?.Snapshot();
        }
    }

    private async Task RunMigrationsAsync(MigrationJob job)
    {
        try
        {
            foreach (string id in job.Ids)
            {
                job.Begin(id);
                await _migrations.ApplyAsync(id, CancellationToken.None);
                job.Finish(id);
            }

            job.Succeed();
            _logger.LogWarning("Database updates finished: {Count} applied, started by {Actor}.", job.Ids.Count, job.StartedBy);
        }
        catch (Exception ex)
        {
            job.Fail(ex.GetBaseException().Message);
            _logger.LogError(ex, "Database updates stopped, started by {Actor}.", job.StartedBy);
        }
    }

    private async Task RestartSoonAsync()
    {
        // Long enough for the response to reach the browser.
        await Task.Delay(TimeSpan.FromSeconds(2));
        _lifetime.StopApplication();
    }

    private (SetupProvider Provider, string ConnectionString) Current()
    {
        string code = DatabaseProviders.Normalise(_configuration[DatabaseProviders.ConfigurationKey]);
        return (DatabaseSetupCatalog.Find(code)!, _configuration.GetConnectionString("Default") ?? string.Empty);
    }

    /// <summary>The proposed values for the CURRENT provider, with a blank password taken from the current connection.</summary>
    private Result<(SetupProvider Provider, Dictionary<string, string?> Values)> Resolve(DatabaseConnectionRequest request)
    {
        (SetupProvider provider, string current) = Current();
        Dictionary<string, string?> values = new(request.Values ?? [], StringComparer.Ordinal);
        Dictionary<string, string?> existing = DatabaseSetupCatalog.ValuesFrom(provider.Code, current);

        foreach (SetupField field in provider.Fields.Where(f => f.Type == "password"))
        {
            if (string.IsNullOrEmpty(values.GetValueOrDefault(field.Key)))
            {
                values[field.Key] = existing.GetValueOrDefault(field.Key);
            }
        }

        Dictionary<string, string[]> errors = DatabaseSetupCatalog.Validate(provider, values);

        if (errors.Count > 0)
        {
            return Result<(SetupProvider, Dictionary<string, string?>)>.Failure(new AppError(
                "validation_failed", "Some of the connection details are missing or wrong.", ErrorKind.Validation, errors));
        }

        return Result.Success((provider, values));
    }

    /// <summary>The configuration source that supplies ConnectionStrings:Default (the last one wins).</summary>
    private SettingsSourceDto DescribeSource()
    {
        if (_configuration is IConfigurationRoot root)
        {
            foreach (IConfigurationProvider source in root.Providers.Reverse())
            {
                if (!source.TryGet("ConnectionStrings:Default", out string? value) || string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                return source switch
                {
                    // Phase 12D — recognised by its marker, not by the file still being there:
                    // deleting the file does not change the connection until the API restarts.
                    MemoryConfigurationProvider when source.TryGet(SetupSettingsStore.SavedSettingsFileKey, out string? file) =>
                        File.Exists(file)
                            ? new SettingsSourceDto("Saved by the Setup page or this screen", file, true, null)
                            : new SettingsSourceDto(
                                "Saved by the Setup page or this screen, and loaded when the API started. The file has since been removed; restart the API to use the other settings.",
                                file, true, null),
                    MemoryConfigurationProvider when File.Exists(_paths.SettingsFile) =>
                        new SettingsSourceDto("Saved by the Setup page or this screen", _paths.SettingsFile, true, null),
                    FileConfigurationProvider file =>
                        new SettingsSourceDto(
                            file.Source.Path ?? "a settings file",
                            null,
                            true,
                            null),
                    EnvironmentVariablesConfigurationProvider =>
                        new SettingsSourceDto(
                            "An environment variable (ConnectionStrings__Default)",
                            null,
                            false,
                            "The connection string comes from an environment variable, which would override anything saved here. Change it where it is set."),
                    CommandLineConfigurationProvider =>
                        new SettingsSourceDto(
                            "The command line",
                            null,
                            false,
                            "The connection string comes from the command line, which would override anything saved here. Change it there."),
                    _ => new SettingsSourceDto(
                        source.GetType().Name,
                        null,
                        false,
                        "The connection string comes from a source this screen cannot write to.")
                };
            }
        }

        return new SettingsSourceDto("Unknown", null, false, "The connection string's source could not be determined.");
    }

    /// <summary>Progress of one run of pending migrations. Thread-safe.</summary>
    private sealed class MigrationJob
    {
        private readonly object _gate = new();
        private readonly List<string> _applied = [];
        private string _state = "running";
        private string? _current;
        private string? _error;
        private DateTimeOffset? _finished;

        public MigrationJob(IReadOnlyList<string> ids, string startedBy)
        {
            Ids = ids;
            StartedBy = startedBy;
            StartedAtUtc = DateTimeOffset.UtcNow;
        }

        public IReadOnlyList<string> Ids { get; }
        public string StartedBy { get; }
        public DateTimeOffset StartedAtUtc { get; }

        public string State
        {
            get
            {
                lock (_gate)
                {
                    return _state;
                }
            }
        }

        public void Begin(string id)
        {
            lock (_gate)
            {
                _current = id;
            }
        }

        public void Finish(string id)
        {
            lock (_gate)
            {
                _applied.Add(id);
                _current = null;
            }
        }

        public void Succeed()
        {
            lock (_gate)
            {
                _state = "succeeded";
                _finished = DateTimeOffset.UtcNow;
            }
        }

        public void Fail(string error)
        {
            lock (_gate)
            {
                _state = "failed";
                _error = error;
                _finished = DateTimeOffset.UtcNow;
            }
        }

        public MigrationJobDto Snapshot()
        {
            lock (_gate)
            {
                return new MigrationJobDto(
                    _state, Ids.Count, _applied.Count, _current, _error, _applied.ToList(), StartedBy, StartedAtUtc, _finished);
            }
        }
    }
}
