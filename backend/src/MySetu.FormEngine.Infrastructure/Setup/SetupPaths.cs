using Microsoft.Extensions.Configuration;

namespace MySetu.FormEngine.Infrastructure.Setup;

/// <summary>
/// Phase 12B — where the Setup page keeps its files on the server:
///
///   database.settings.json   the database chosen on the Setup page (password encrypted)
///   setup-key.txt            the one-time key that unlocks the Setup page (deleted after setup)
///   keys/                    the encryption keys for the password
///
/// The folder is App_Data under the API by default. Set "Setup:DataDirectory" to a
/// folder outside the deployment when a redeploy replaces the whole API folder, so
/// the settings survive it. The folder is never served over HTTP: ASP.NET Core only
/// serves files from wwwroot.
/// </summary>
public sealed class SetupPaths
{
    public const string DataDirectoryKey = "Setup:DataDirectory";

    public SetupPaths(string dataDirectory)
    {
        DataDirectory = Path.GetFullPath(dataDirectory);
    }

    public string DataDirectory { get; }

    public string SettingsFile => Path.Combine(DataDirectory, "database.settings.json");

    public string SetupKeyFile => Path.Combine(DataDirectory, "setup-key.txt");

    public string KeysDirectory => Path.Combine(DataDirectory, "keys");

    public static SetupPaths From(IConfiguration configuration, string contentRootPath)
    {
        string? configured = configuration[DataDirectoryKey];

        string directory = string.IsNullOrWhiteSpace(configured)
            ? Path.Combine(contentRootPath, "App_Data")
            : Path.IsPathRooted(configured)
                ? configured
                : Path.Combine(contentRootPath, configured);

        return new SetupPaths(directory);
    }
}
