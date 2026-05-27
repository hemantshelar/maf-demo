using EntraSpGovernance.Core.Models;
using Microsoft.Extensions.Configuration;

namespace EntraSpGovernance.Core.Tests;

public class GovernanceOptionsTests
{
    [Fact]
    public void DefaultAppTags_ContainsTagsMissing()
    {
        var options = new GovernanceOptions();
        Assert.Contains("TagsMissing: true", options.DefaultAppTags);
    }

    [Fact]
    public void GovernanceSection_BindsDefaultAppTags()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Governance:DefaultAppTags:0"] = "Environment: DEV",
                ["Governance:DefaultAppTags:1"] = "TagsMissing: true",
            })
            .Build();

        var options = configuration.GetSection(GovernanceOptions.SectionName).Get<GovernanceOptions>();

        Assert.NotNull(options);
        Assert.Contains("Environment: DEV", options!.DefaultAppTags);
        Assert.Contains("TagsMissing: true", options.DefaultAppTags);
    }
}
