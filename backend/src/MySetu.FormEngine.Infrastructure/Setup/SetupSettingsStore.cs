using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.Memory;
using MySetu.FormEngine.Infrastructure.Persistence;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>
/// Phase 12B — reads and writes the database settings the Setup page saves.
///
/// The connection string is stored encrypted with ASP.NET Core Data Protection. On
/// Windows the encryption keys are themselves protected with DPAPI for the machine,
/// so a copy of the folder is useless on another server. On Linux the keys are kept
/// beside the settings; restrict the folder to the account the API runs as.
///
/// The file is loaded into configuration at startup as Database:Provider and
/// ConnectionStrings:Default, above appsettings*.json (and user secrets) and below
/// environment variables and the command line, so an operator can still override it.
/// </summary>
public static class SetupSettingsStore
{
    private const string ApplicationName = "MySetu.FormEngine";

    /// <summary>Phase 12D — set only by the settings this class loads: the file they came from.</summary>
    public const string SavedSettingsFileKey = "Setup:SavedSettingsFile";
    private const string Purpose = "MySetu.FormEngine.Setup.ConnectionString.v1";

    private static readonly JsonSerializerOptions WriteOptions = new() { WriteIndented = true };

    /// <summary>
    /// The engine has a database when it has a connection string, from any source.
    /// Every deployment from before Phase 12B has one in appsettings.json, so they
    /// never see the Setup page.
    /// </summary>
    public static bool IsDatabaseConfigured(IConfiguration configuration)
        => !string.IsNullOrWhiteSpace(configuration.GetConnectionString("Default"));

    /// <summary>Saves the database chosen on the Setup page. Written to a temporary file and then moved, so a crash never leaves half a file.</summary>
    public static void Save(SetupPaths paths, string provider, string connectionString, string description)
    {
        Directory.CreateDirectory(paths.DataDirectory);

        JsonObject document = new()
        {
            ["Database"] = new JsonObject
            {
                ["Provider"] = provider,
                ["ProtectedConnectionString"] = CreateProtector(paths).Protect(connectionString)
            },
            ["Setup"] = new JsonObject
            {
                ["CompletedAtUtc"] = DateTimeOffset.UtcNow.ToString("O"),
                ["Target"] = description
            }
        };

        string temporary = paths.SettingsFile + ".tmp";
        File.WriteAllText(temporary, document.ToJsonString(WriteOptions));
        File.Move(temporary, paths.SettingsFile, overwrite: true);
    }

    /// <summary>The saved provider and plain connection string, or null when Setup has not saved anything.</summary>
    public static (string Provider, string ConnectionString)? Load(SetupPaths paths)
    {
        if (!File.Exists(paths.SettingsFile))
        {
            return null;
        }

        JsonNode? root = JsonNode.Parse(File.ReadAllText(paths.SettingsFile));
        string? provider = root?["Database"]?["Provider"]?.GetValue<string>();
        string? protectedConnectionString = root?["Database"]?["ProtectedConnectionString"]?.GetValue<string>();

        if (string.IsNullOrWhiteSpace(provider) || string.IsNullOrWhiteSpace(protectedConnectionString))
        {
            throw new InvalidOperationException(
                $"{paths.SettingsFile} is incomplete. Delete it to run the Setup page again.");
        }

        try
        {
            return (provider, CreateProtector(paths).Unprotect(protectedConnectionString));
        }
        catch (Exception ex) when (ex is System.Security.Cryptography.CryptographicException or FormatException)
        {
            throw new InvalidOperationException(
                $"The saved database settings in {paths.SettingsFile} cannot be decrypted. " +
                $"They were saved on another server or the keys in {paths.KeysDirectory} were removed. " +
                "Delete the settings file to run the Setup page again.", ex);
        }
    }

    /// <summary>
    /// Called from Program.cs before anything reads the connection string. Does nothing
    /// when the Setup page has never saved settings.
    /// </summary>
    public static void AddSetupSettings(this IConfigurationManager configuration, string contentRootPath)
    {
        SetupPaths paths = SetupPaths.From(configuration, contentRootPath);
        (string Provider, string ConnectionString)? saved = Load(paths);

        if (saved is null)
        {
            return;
        }

        MemoryConfigurationSource source = new()
        {
            InitialData = new Dictionary<string, string?>
            {
                [DatabaseProviders.ConfigurationKey] = saved.Value.Provider,
                ["ConnectionStrings:Default"] = saved.Value.ConnectionString,
                // Phase 12D — marks this source as ours, so the Database page can name it
                // even after the file has been removed while the API is running.
                [SavedSettingsFileKey] = paths.SettingsFile
            }
        };

        // Right after the last settings file (appsettings*.json, user secrets), so
        // environment variables and the command line still win.
        int lastFile = -1;

        for (int i = 0; i < configuration.Sources.Count; i++)
        {
            if (configuration.Sources[i] is FileConfigurationSource)
            {
                lastFile = i;
            }
        }

        configuration.Sources.Insert(lastFile + 1, source);
    }

    private static IDataProtector CreateProtector(SetupPaths paths)
    {
        Directory.CreateDirectory(paths.KeysDirectory);

        IDataProtectionProvider provider = DataProtectionProvider.Create(
            new DirectoryInfo(paths.KeysDirectory),
            builder =>
            {
                builder.SetApplicationName(ApplicationName);

                if (OperatingSystem.IsWindows())
                {
                    builder.ProtectKeysWithDpapi(protectToLocalMachine: true);
                }
            });

        return provider.CreateProtector(Purpose);
    }
}
