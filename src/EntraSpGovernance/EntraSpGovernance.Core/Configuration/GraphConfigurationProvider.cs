using System.Reflection;
using Azure.Identity;
using Microsoft.Extensions.Configuration;
using Microsoft.Graph;

namespace EntraSpGovernance.Core.Configuration;

public sealed class GraphConfigurationProvider
{
    private readonly IConfiguration _configuration;
    private readonly string _configSource;

    public GraphConfigurationProvider(Assembly? hostAssembly = null)
    {
        var (configuration, source) = AppConfigurationBuilder.BuildPrimary(hostAssembly);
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

    public async Task<GraphServiceClient> CreateGraphServiceClientAsync(
        bool validateToken = false,
        CancellationToken cancellationToken = default)
    {
        var opts = GetAppRegMafDemoOptions();
        if (validateToken)
            await GraphAuthValidator.ValidateAsync(opts, cancellationToken);

        return CreateGraphServiceClientFromOptions(opts);
    }

    public GraphServiceClient CreateGraphServiceClient() =>
        CreateGraphServiceClientFromOptions(GetAppRegMafDemoOptions());

    private static GraphServiceClient CreateGraphServiceClientFromOptions(AppRegMafDemoOptions opts)
    {
        var credential = new ClientSecretCredential(opts.TenantId, opts.ClientId, opts.ClientSecret);
        return new GraphServiceClient(credential, scopes: ["https://graph.microsoft.com/.default"]);
    }

}
