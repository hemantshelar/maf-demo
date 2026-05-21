using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Graph;

namespace EntraSpGovernance.Core.Configuration;

public sealed class GraphConfigurationProvider
{
    public const string SecretsFileName = "secrets.json";
    public const string LocalSettingsFileName = "localsettings.json";

    private readonly IConfiguration _configuration;
    private readonly string _configSource;

    public GraphConfigurationProvider(string? basePath = null)
    {
        basePath ??= FindRepoRoot() ?? Directory.GetCurrentDirectory();
        var (configuration, source) = BuildConfiguration(basePath);
        _configuration = configuration;
        _configSource = source;
    }

    public GraphConfigurationProvider(IConfiguration configuration, string configSource)
    {
        _configuration = configuration;
        _configSource = configSource;
    }

    public string ConfigSource => _configSource;

    public int GraphPageSize =>
        int.TryParse(_configuration["ENTRA_GRAPH_PAGE_SIZE"], out var size) && size > 0
            ? size
            : 999;

    public AppRegMafDemoOptions GetAppRegMafDemoOptions()
    {
        var options = new AppRegMafDemoOptions();
        _configuration.GetSection(AppRegMafDemoOptions.SectionName).Bind(options);
        options.Validate();
        return options;
    }

    public GraphServiceClient CreateGraphServiceClient()
    {
        var opts = GetAppRegMafDemoOptions();
        var credential = new ClientSecretCredential(opts.TenantId, opts.ClientId, opts.ClientSecret);
        return new GraphServiceClient(credential, scopes: ["https://graph.microsoft.com/.default"]);
    }

    private static (IConfiguration Configuration, string Source) BuildConfiguration(string basePath)
    {
        var secretsPath = Path.Combine(basePath, SecretsFileName);
        var localSettingsPath = Path.Combine(basePath, LocalSettingsFileName);

        if (File.Exists(secretsPath))
        {
            return (new ConfigurationBuilder()
                .AddJsonFile(secretsPath, optional: false, reloadOnChange: false)
                .AddEnvironmentVariables()
                .Build(), SecretsFileName);
        }

        if (File.Exists(localSettingsPath))
        {
            return (new ConfigurationBuilder()
                .AddJsonFile(localSettingsPath, optional: false, reloadOnChange: false)
                .AddEnvironmentVariables()
                .Build(), LocalSettingsFileName);
        }

        return (new ConfigurationBuilder()
            .AddEnvironmentVariables()
            .Build(), "EnvironmentVariables");
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(Directory.GetCurrentDirectory());
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, SecretsFileName)) ||
                File.Exists(Path.Combine(dir.FullName, LocalSettingsFileName)) ||
                File.Exists(Path.Combine(dir.FullName, "EntraSpGovernance.sln")))
            {
                return dir.FullName;
            }

            dir = dir.Parent;
        }

        return null;
    }
}
