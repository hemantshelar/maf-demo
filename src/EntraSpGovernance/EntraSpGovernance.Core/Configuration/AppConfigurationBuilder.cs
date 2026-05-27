using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Configuration.UserSecrets;
using EntraSpGovernance.Core.Models;

namespace EntraSpGovernance.Core.Configuration;

public static class AppConfigurationBuilder
{
    public const string LocalSettingsFileName = "localsettings.json";

    /// <summary>
    /// User Secrets → localsettings.json (repo root, optional) → environment variables.
    /// UserSecretsId is read from the host project's csproj (UserSecretsId MSBuild property).
    /// </summary>
    public static (IConfiguration Configuration, string Source) BuildPrimary(Assembly? hostAssembly = null) =>
        Build(hostAssembly, appSettingsPath: null);

    /// <summary>
    /// User Secrets → localsettings.json → appsettings.json → environment variables.
    /// </summary>
    public static (IConfiguration Configuration, string Source) BuildWithAppSettings(
        Assembly? hostAssembly = null,
        string? appSettingsPath = null,
        string? basePath = null) =>
        Build(hostAssembly, appSettingsPath ?? Path.Combine(AppContext.BaseDirectory, "appsettings.json"), basePath);

    public static GovernanceOptions GetGovernanceOptions(Assembly? hostAssembly = null)
    {
        var (configuration, _) = BuildWithAppSettings(hostAssembly);
        return configuration.GetSection(GovernanceOptions.SectionName).Get<GovernanceOptions>()
            ?? new GovernanceOptions();
    }

    private static (IConfiguration Configuration, string Source) Build(
    Assembly? hostAssembly,
    string? appSettingsPath,
    string? basePath = null)
    {
        hostAssembly ??= Assembly.GetEntryAssembly() ?? Assembly.GetExecutingAssembly();
        basePath ??= FindRepoRoot() ?? Directory.GetCurrentDirectory();

        var builder = new ConfigurationBuilder();
        var sources = new List<string>();

        if (hostAssembly is not null &&
            hostAssembly.GetCustomAttribute<UserSecretsIdAttribute>()?.UserSecretsId is not null)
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

        if (!string.IsNullOrEmpty(appSettingsPath) && File.Exists(appSettingsPath))
        {
            builder.AddJsonFile(appSettingsPath, optional: true, reloadOnChange: false);
            sources.Add("appsettings.json");
        }

        builder.AddEnvironmentVariables();

        var label = sources.Count > 0 ? string.Join(" + ", sources) : "EnvironmentVariables";
        return (builder.Build(), label);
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
