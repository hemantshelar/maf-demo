using System.Reflection;
using Microsoft.Extensions.Configuration;

namespace EntraSpGovernance.Core.Configuration;

public static class AppConfigurationBuilder
{
    public const string LocalSettingsFileName = "localsettings.json";

    /// <summary>
    /// Shared User Secrets id (Visual Studio: Manage User Secrets on Cli or Chat).
    /// </summary>
    public const string UserSecretsId = "e95ff8a9-0762-4757-b605-87378693f08f";

    /// <summary>
    /// Load order: User Secrets → localsettings.json (repo root, optional) → environment variables.
    /// </summary>
    public static (IConfiguration Configuration, string Source) BuildPrimary(Assembly? hostAssembly = null)
    {
        hostAssembly ??= Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        var basePath = FindRepoRoot() ?? Directory.GetCurrentDirectory();
        var localSettingsPath = Path.Combine(basePath, LocalSettingsFileName);

        var builder = new ConfigurationBuilder();
        var sources = new List<string>();

        if (hostAssembly is not null)
        {
            builder.AddUserSecrets(hostAssembly, optional: true);
            sources.Add("UserSecrets");
        }

        if (File.Exists(localSettingsPath))
        {
            builder.AddJsonFile(localSettingsPath, optional: false, reloadOnChange: false);
            sources.Add(LocalSettingsFileName);
        }

        builder.AddEnvironmentVariables();
        if (sources.Count == 0)
            sources.Add("EnvironmentVariables");

        return (builder.Build(), string.Join(" + ", sources));
    }

    /// <summary>
    /// User Secrets + optional localsettings + appsettings.json + environment variables.
    /// </summary>
    public static (IConfiguration Configuration, string Source) BuildWithAppSettings(
        Assembly? hostAssembly = null,
        string? appSettingsPath = null,
        string? basePath = null)
    {
        hostAssembly ??= Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        basePath ??= FindRepoRoot() ?? Directory.GetCurrentDirectory();

        var builder = new ConfigurationBuilder();
        var sources = new List<string>();

        if (hostAssembly is not null)
        {
            builder.AddUserSecrets(hostAssembly, optional: true);
            sources.Add("UserSecrets");
        }

        var localSettingsPath = Path.Combine(basePath, LocalSettingsFileName);
        if (File.Exists(localSettingsPath))
        {
            builder.AddJsonFile(localSettingsPath, optional: false, reloadOnChange: false);
            sources.Add(LocalSettingsFileName);
        }

        appSettingsPath ??= Path.Combine(AppContext.BaseDirectory, "appsettings.json");
        if (File.Exists(appSettingsPath))
        {
            builder.AddJsonFile(appSettingsPath, optional: true, reloadOnChange: false);
            sources.Add("appsettings.json");
        }

        builder.AddEnvironmentVariables();

        var label = sources.Count > 0 ? string.Join(" + ", sources) : "EnvironmentVariables";
        return (builder.Build(), label);
    }

    public static string GetUserSecretsFilePath()
    {
        if (OperatingSystem.IsWindows())
        {
            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            return Path.Combine(appData, "Microsoft", "UserSecrets", UserSecretsId, "secrets.json");
        }

        if (OperatingSystem.IsMacOS())
        {
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".microsoft", "usersecrets", UserSecretsId, "secrets.json");
        }

        var xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME");
        var configHome = string.IsNullOrEmpty(xdg)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".dotnet")
            : Path.Combine(xdg, "dotnet");
        return Path.Combine(configHome, "usersecrets", UserSecretsId, "secrets.json");
    }

    public static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, LocalSettingsFileName)) ||
                File.Exists(Path.Combine(dir.FullName, "EntraSpGovernance.slnx")) ||
                File.Exists(Path.Combine(dir.FullName, "EntraSpGovernance.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
