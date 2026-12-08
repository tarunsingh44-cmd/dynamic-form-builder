using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using MySetu.FormEngine.Application.Common;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>What the database step sends: the provider and its field values.</summary>
public sealed class SetupDatabaseRequest
{
    public string? Provider { get; set; }

    public Dictionary<string, string?> Values { get; set; } = [];
}

public sealed class SetupAdministratorRequest
{
    public string? UserName { get; set; }
    public string? Email { get; set; }
    public string? FullName { get; set; }
    public string? Password { get; set; }
}

public sealed class SetupInstallRequest
{
    public string? Provider { get; set; }

    public Dictionary<string, string?> Values { get; set; } = [];

    public SetupAdministratorRequest? Administrator { get; set; }
}

/// <summary>One line of the install progress list. Status is pending, running, done or failed.</summary>
public sealed record SetupStepDto(string Key, string Label, string Status, string? Detail);

/// <summary>State is idle, running, succeeded or failed.</summary>
public sealed record InstallStatusDto(string State, IReadOnlyList<SetupStepDto> Steps, string? Error, string? Target);

/// <summary>
/// GET /api/setup/status. Required is false once the API has a database — that is
/// all the normal API ever answers. The rest is only filled while Setup is running.
/// </summary>
public sealed record SetupStatusDto(
    bool Required,
    IReadOnlyList<SetupProvider>? Providers = null,
    string? SetupKeyFile = null);

/// <summary>
/// Phase 12B — the Setup page's server side. Lives only while the API has no
/// database (see SetupHost); the normal API never registers it.
///
/// Every call except the status needs the one-time setup key. The key is printed in
/// the API's log and saved in setup-key.txt when the API starts without a database,
/// and is deleted once setup succeeds. Five wrong keys lock the page for 15 minutes.
/// Nothing the browser says is trusted: the install request is validated and the
/// connection tested again here, whatever the page showed.
/// </summary>
public sealed class SetupService
{
    public const int MaxFailedKeyAttempts = 5;
    public static readonly TimeSpan KeyLockout = TimeSpan.FromMinutes(15);

    private const string KeyAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly SetupPaths _paths;
    private readonly IDatabaseConnectionTester _tester;
    private readonly IDatabaseInstaller _installer;
    private readonly ILogger<SetupService> _logger;
    private readonly TimeProvider _time;

    private readonly object _gate = new();
    private int _failedKeyAttempts;
    private DateTimeOffset? _lockedUntil;
    private InstallJob? _job;

    public SetupService(
        SetupPaths paths,
        IDatabaseConnectionTester tester,
        IDatabaseInstaller installer,
        ILogger<SetupService> logger,
        TimeProvider? time = null)
    {
        _paths = paths;
        _tester = tester;
        _installer = installer;
        _logger = logger;
        _time = time ?? TimeProvider.System;

        SetupKey = LoadOrCreateKey();
    }

    /// <summary>The key printed at startup. Survives a restart while setup is unfinished.</summary>
    public string SetupKey { get; }

    /// <summary>Raised once, after every install step has succeeded. The host stops the API.</summary>
    public event Action? Completed;

    /// <summary>
    /// Anyone may read this, so it carries no install details (they name the server
    /// and the login); progress needs the key.
    /// </summary>
    public SetupStatusDto GetStatus()
        => new(true, DatabaseSetupCatalog.Providers, _paths.SetupKeyFile);

    /// <summary>Checks the key from the X-Setup-Key header. Null when it is right.</summary>
    public AppError? CheckKey(string? candidate)
    {
        lock (_gate)
        {
            DateTimeOffset now = _time.GetUtcNow();

            if (_lockedUntil is { } until && until > now)
            {
                return new AppError(
                    "setup_locked",
                    $"Too many wrong setup keys. Try again after {until.ToLocalTime():HH:mm}.",
                    ErrorKind.Forbidden);
            }

            if (KeysMatch(SetupKey, candidate))
            {
                _failedKeyAttempts = 0;
                _lockedUntil = null;
                return null;
            }

            _failedKeyAttempts++;

            if (_failedKeyAttempts >= MaxFailedKeyAttempts)
            {
                _lockedUntil = now.Add(KeyLockout);
                _failedKeyAttempts = 0;
                _logger.LogWarning("Setup page locked for {Minutes} minutes after {Attempts} wrong setup keys.",
                    KeyLockout.TotalMinutes, MaxFailedKeyAttempts);
            }

            int left = MaxFailedKeyAttempts - _failedKeyAttempts;

            return new AppError(
                "invalid_setup_key",
                _lockedUntil is null
                    ? $"That setup key is not right. {left} attempt(s) left before the page locks for {KeyLockout.TotalMinutes:0} minutes."
                    : $"That setup key is not right. The page is locked for {KeyLockout.TotalMinutes:0} minutes.",
                // 403, not 401: a 401 makes the Angular app try to refresh a sign-in session.
                ErrorKind.Forbidden);
        }
    }

    public async Task<Result<ConnectionTestResult>> TestConnectionAsync(SetupDatabaseRequest request, CancellationToken ct)
    {
        Result<(SetupProvider Provider, string ConnectionString)> target = ResolveTarget(request.Provider, request.Values, connectTimeoutSeconds: 10);

        if (target.Failed)
        {
            return Result<ConnectionTestResult>.Failure(target.Error!);
        }

        ConnectionTestResult result = await _tester.TestAsync(target.Value.Provider.Code, target.Value.ConnectionString, ct);
        return Result.Success(result);
    }

    /// <summary>
    /// Validates everything, including the administrator password against the API's
    /// Identity rules, then starts the install in the background. Progress is read
    /// with <see cref="CurrentInstall"/>.
    /// </summary>
    public async Task<Result<InstallStatusDto>> StartInstallAsync(SetupInstallRequest request, CancellationToken ct)
    {
        lock (_gate)
        {
            if (_job is { State: "running" or "succeeded" })
            {
                return Result<InstallStatusDto>.Failure(new AppError(
                    "install_in_progress",
                    _job.State == "running" ? "Install is already running." : "Install has already finished.",
                    ErrorKind.Conflict));
            }
        }

        Result<(SetupProvider Provider, string ConnectionString)> target = ResolveTarget(request.Provider, request.Values, connectTimeoutSeconds: null);

        if (target.Failed)
        {
            return Result<InstallStatusDto>.Failure(target.Error!);
        }

        SetupAdministratorRequest admin = request.Administrator ?? new SetupAdministratorRequest();
        Dictionary<string, string[]> errors = [];

        string userName = (admin.UserName ?? string.Empty).Trim();
        string email = (admin.Email ?? string.Empty).Trim();
        string fullName = (admin.FullName ?? string.Empty).Trim();
        string password = admin.Password ?? string.Empty;

        if (userName.Length == 0)
        {
            errors["administrator.userName"] = ["User name is required."];
        }

        if (email.Length == 0 || !email.Contains('@', StringComparison.Ordinal))
        {
            errors["administrator.email"] = ["A valid email is required."];
        }

        if (fullName.Length == 0)
        {
            errors["administrator.fullName"] = ["Full name is required."];
        }

        if (password.Length == 0)
        {
            errors["administrator.password"] = ["Password is required."];
        }

        SetupAdministrator administrator = new(userName, email, fullName, password);

        if (errors.Count == 0)
        {
            IReadOnlyList<string> passwordProblems = await _installer.CheckPasswordAsync(
                target.Value.Provider.Code, target.Value.ConnectionString, administrator, ct);

            if (passwordProblems.Count > 0)
            {
                errors["administrator.password"] = passwordProblems.ToArray();
            }
        }

        if (errors.Count > 0)
        {
            return Result<InstallStatusDto>.Failure(new AppError(
                "validation_failed", "Some of the details are not right.", ErrorKind.Validation, errors));
        }

        string description = DatabaseSetupCatalog.Describe(target.Value.Provider, request.Values);
        InstallJob job = new(description);

        lock (_gate)
        {
            if (_job is { State: "running" or "succeeded" })
            {
                return Result<InstallStatusDto>.Failure(new AppError(
                    "install_in_progress", "Install is already running.", ErrorKind.Conflict));
            }

            _job = job;
        }

        _logger.LogWarning("Setup: installing on {Target}.", description);

        _ = Task.Run(() => RunAsync(job, target.Value.Provider.Code, target.Value.ConnectionString, administrator));

        return Result.Success(job.Snapshot());
    }

    public InstallStatusDto? CurrentInstall()
    {
        lock (_gate)
        {
            return _job?.Snapshot();
        }
    }

    private async Task RunAsync(InstallJob job, string providerCode, string connectionString, SetupAdministrator administrator)
    {
        try
        {
            job.Begin("connect");
            ConnectionTestResult connection = await _tester.TestAsync(providerCode, connectionString, CancellationToken.None);

            if (!connection.Ok)
            {
                job.Fail("connect", connection.Message);
                return;
            }

            job.Done("connect", connection.Message);

            job.Begin("migrate");
            InstallStepOutcome migrated = await _installer.MigrateAsync(
                providerCode, connectionString, detail => job.Progress("migrate", detail), CancellationToken.None);

            if (!migrated.Succeeded)
            {
                job.Fail("migrate", migrated.Detail);
                return;
            }

            job.Done("migrate", migrated.Detail);

            job.Begin("seed");
            InstallStepOutcome seeded = await _installer.SeedAsync(providerCode, connectionString, administrator, CancellationToken.None);

            if (!seeded.Succeeded)
            {
                job.Fail("seed", seeded.Detail);
                return;
            }

            job.Done("seed", seeded.Detail);

            job.Begin("save");
            SetupSettingsStore.Save(_paths, providerCode, connectionString, job.Target);
            job.Done("save", $"Saved in {_paths.SettingsFile}, with the password encrypted.");

            job.Begin("restart");

            try
            {
                File.Delete(_paths.SetupKeyFile);
            }
            catch (IOException ex)
            {
                _logger.LogWarning(ex, "Setup finished but {File} could not be deleted. Delete it by hand.", _paths.SetupKeyFile);
            }

            job.Done("restart", "The API restarts now with the new database. IIS, a Windows service, systemd and Docker start it again by themselves; with dotnet run, start it again.");
            job.Succeed();

            _logger.LogWarning("Setup finished on {Target}. The API is restarting.", job.Target);
            Completed?.Invoke();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Setup failed.");
            job.FailCurrent(ex.GetBaseException().Message);
        }
    }

    private static Result<(SetupProvider Provider, string ConnectionString)> ResolveTarget(
        string? providerCode, Dictionary<string, string?>? values, int? connectTimeoutSeconds)
    {
        SetupProvider? provider = DatabaseSetupCatalog.Find(providerCode);

        if (provider is null)
        {
            return Result<(SetupProvider, string)>.Failure(new AppError(
                "validation_failed",
                "Choose a database.",
                ErrorKind.Validation,
                new Dictionary<string, string[]> { ["provider"] = ["Choose one of the listed databases."] }));
        }

        values ??= [];
        Dictionary<string, string[]> errors = DatabaseSetupCatalog.Validate(provider, values);

        if (errors.Count > 0)
        {
            return Result<(SetupProvider, string)>.Failure(new AppError(
                "validation_failed", "Some of the connection details are missing or wrong.", ErrorKind.Validation, errors));
        }

        return Result.Success((provider, DatabaseSetupCatalog.BuildConnectionString(provider, values, connectTimeoutSeconds)));
    }

    private string LoadOrCreateKey()
    {
        Directory.CreateDirectory(_paths.DataDirectory);

        if (File.Exists(_paths.SetupKeyFile))
        {
            string existing = File.ReadAllText(_paths.SetupKeyFile).Trim();

            if (Normalise(existing).Length >= 16)
            {
                return existing;
            }
        }

        string raw = RandomNumberGenerator.GetString(KeyAlphabet, 20);
        string key = string.Join("-", Enumerable.Range(0, 5).Select(i => raw.Substring(i * 4, 4)));

        File.WriteAllText(_paths.SetupKeyFile, key + Environment.NewLine);
        return key;
    }

    /// <summary>Case, spaces and dashes do not matter; the comparison takes the same time either way.</summary>
    private static bool KeysMatch(string expected, string? candidate)
    {
        byte[] a = Encoding.UTF8.GetBytes(Normalise(expected));
        byte[] b = Encoding.UTF8.GetBytes(Normalise(candidate ?? string.Empty));

        return a.Length > 0 && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string Normalise(string key)
        => new(key.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>The steps of one install, in order, with their state. Thread-safe.</summary>
    private sealed class InstallJob
    {
        private static readonly (string Key, string Label)[] StepNames =
        [
            ("connect", "Connect to the database server"),
            ("migrate", "Create the database and tables"),
            ("seed", "Roles, permissions and administrator"),
            ("save", "Save the database settings"),
            ("restart", "Restart the API")
        ];

        private readonly object _gate = new();
        private readonly Dictionary<string, (string Status, string? Detail)> _steps;
        private string _state = "running";
        private string? _error;

        public InstallJob(string target)
        {
            Target = target;
            _steps = StepNames.ToDictionary(s => s.Key, _ => ("pending", (string?)null));
        }

        public string Target { get; }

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

        public void Begin(string step) => Set(step, "running", null);

        public void Progress(string step, string detail) => Set(step, "running", detail);

        public void Done(string step, string? detail) => Set(step, "done", detail);

        public void Fail(string step, string detail)
        {
            lock (_gate)
            {
                _steps[step] = ("failed", detail);
                _state = "failed";
                _error = detail;
            }
        }

        public void FailCurrent(string detail)
        {
            lock (_gate)
            {
                string step = StepNames.Select(s => s.Key).FirstOrDefault(k => _steps[k].Status == "running")
                              ?? StepNames.Select(s => s.Key).FirstOrDefault(k => _steps[k].Status == "pending")
                              ?? StepNames[^1].Key;
                _steps[step] = ("failed", detail);
                _state = "failed";
                _error = detail;
            }
        }

        public void Succeed()
        {
            lock (_gate)
            {
                _state = "succeeded";
            }
        }

        public InstallStatusDto Snapshot()
        {
            lock (_gate)
            {
                return new InstallStatusDto(
                    _state,
                    StepNames.Select(s => new SetupStepDto(s.Key, s.Label, _steps[s.Key].Status, _steps[s.Key].Detail)).ToList(),
                    _error,
                    Target);
            }
        }

        private void Set(string step, string status, string? detail)
        {
            lock (_gate)
            {
                _steps[step] = (status, detail ?? _steps[step].Detail);
            }
        }
    }
}
